#nullable enable
using Inventory_System.Models;
using Inventory_System.Premises;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Reflection;

namespace Inventory_System.dbContext;

public partial class Cont_maintContext
{
    #region إعداد لقطة سجل التغييرات
    // يحتفظ بالحالة والقيم التي تغيّرت قبل أن يعتمدها EF Core في قاعدة البيانات.
    private sealed record ObservedValue(string Name, string? OldValue, string? NewValue);
    private sealed record ObservedChange(object Entity, IEntityType EntityType, EntityState State,
        IReadOnlyList<ObservedValue> Values, IKey PrimaryKey, string? RecordName);

    private bool writingObserver;

    // يجمع التغييرات الحقيقية على الحقول مع استثناء جدولي المراقبة لمنع التكرار.
    private List<ObservedChange> CaptureObserverChanges()
    {
        ChangeTracker.DetectChanges();
        var changes = new List<ObservedChange>();
        foreach (var entry in ChangeTracker.Entries()
                     .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var tableName = entry.Metadata.GetTableName();
            if (tableName is null || tableName.Equals("T_Observer", StringComparison.OrdinalIgnoreCase)
                || tableName.Equals("T_app_moniter", StringComparison.OrdinalIgnoreCase)
                || entry.Metadata.FindPrimaryKey() is not { } primaryKey)
                continue;

            var values = new List<ObservedValue>();
            foreach (var property in entry.Metadata.GetProperties().Where(x => !x.IsShadowProperty()))
            {
                if (property.PropertyInfo is null) continue;
                if (entry.State == EntityState.Modified && !entry.Property(property.Name).IsModified) continue;

                var oldValue = entry.State == EntityState.Added ? null : FormatAuditValue(entry.OriginalValues[property.Name]);
                var newValue = entry.State == EntityState.Deleted ? null : FormatAuditValue(entry.CurrentValues[property.Name]);
                if (entry.State == EntityState.Modified && string.Equals(oldValue, newValue, StringComparison.Ordinal)) continue;
                values.Add(new ObservedValue(property.Name, oldValue, newValue));
            }

            if (values.Count > 0)
                changes.Add(new ObservedChange(entry.Entity, entry.Metadata, entry.State, values, primaryKey,
                    ReadAuditRecordName(entry)));
        }
        return changes;
    }

    // يحول القيم إلى نصوص ثابتة ويحدها بطول أعمدة سجل المراقبة.
    private static string? FormatAuditValue(object? value)
    {
        if (value is null) return null;
        if (value is byte[]) return "[بيانات ثنائية]";
        var text = value is IFormattable formatted
            ? formatted.ToString(null, CultureInfo.InvariantCulture)
            : value.ToString();
        return LimitAuditText(text, 250);
    }

    private static string? LimitAuditText(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
    #endregion

    #region حفظ سجل العمليات داخل معاملة التغيير
    // يسجل الإضافة والتعديل والحذف مع حفظ العملية وسجلها ضمن معاملة واحدة.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (writingObserver || !TryGetObserverSession(out var userId, out var branchId, out var locationId, out var location))
            return base.SaveChanges(acceptAllChangesOnSuccess);

        var changes = CaptureObserverChanges();
        if (changes.Count == 0) return base.SaveChanges(acceptAllChangesOnSuccess);

        using var transaction = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        var auditRows = BuildObserverRows(changes, userId, branchId, locationId, location);
        try
        {
            if (auditRows.Count > 0)
            {
                writingObserver = true;
                T_Observers.AddRange(auditRows);
                base.SaveChanges();
            }
            transaction?.Commit();
            return result;
        }
        catch
        {
            transaction?.Rollback();
            throw;
        }
        finally { writingObserver = false; }
    }

    // يغطي حفظ EF Core غير المتزامن ويحافظ على اتساق سجل المراقبة مع بيانات العمل.
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (writingObserver || !TryGetObserverSession(out var userId, out var branchId, out var locationId, out var location))
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        var changes = CaptureObserverChanges();
        if (changes.Count == 0)
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        await using var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var auditRows = BuildObserverRows(changes, userId, branchId, locationId, location);
        try
        {
            if (auditRows.Count > 0)
            {
                writingObserver = true;
                T_Observers.AddRange(auditRows);
                await base.SaveChangesAsync(cancellationToken);
            }
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally { writingObserver = false; }
    }

    // يربط كل حدث بالمستخدم والفرع والموقع الفعليين في جلسة الدخول.
    private static bool TryGetObserverSession(out int userId, out short branchId, out short locationId, out string location)
    {
        var user = PremisesSection.User;
        var currentLocation = App.location;
        userId = user?.User_ID ?? 0;
        branchId = currentLocation is null ? (short)0 : checked((short)currentLocation.Branch_ID);
        locationId = currentLocation is null ? (short)0 : checked((short)currentLocation.Location_ID);
        location = currentLocation?.Location ?? string.Empty;
        return user is not null && currentLocation is not null && userId > 0 && branchId > 0
            && locationId > 0 && !string.IsNullOrWhiteSpace(location);
    }

    // يسجل أوامر SQL المباشرة بصيغة عملية واحدة دون أسماء حقول في التفاصيل.
    internal static T_Observer CreateManualObserverRecord(byte actionType, string tableName, long actionId,
        string fieldName, string? oldValue, string? newValue, string? info, string? auditLocation = null,
        string? recordName = null)
    {
        if (!TryGetObserverSession(out var userId, out var branchId, out var locationId, out var currentLocation))
            throw new InvalidOperationException("لا يمكن تسجيل العملية دون مستخدم وموقع دخول صالحين.");

        // يتجاهل التفاصيل الواردة من الاستدعاء حتى لا تسجل أسماء الحقول والمفاتيح.
        _ = info;
        return new T_Observer
        {
            Action_ID = actionId,
            Action_Date = DateOnly.FromDateTime(DateTime.Today),
            User_Nam = userId,
            Action_Type = actionType,
            Date_Name = LimitAuditText(tableName, 50) ?? "غير محدد",
            Filed_Name = actionType is 1 or 3 ? "السجل كاملًا" : LimitAuditText(fieldName, 50) ?? "غير محدد",
            Old_Value = actionType is 1 or 3 ? null : LimitAuditText(oldValue, 250),
            New_Value = actionType is 1 or 3 ? null : LimitAuditText(newValue, 250),
            Info = BuildObserverInfo(actionType, actionId, recordName),
            Branch_ID = branchId,
            Location_ID = locationId,
            Location = LimitAuditText(auditLocation ?? currentLocation, 200) ?? string.Empty
        };
    }

    // ينشئ صفًا واحدًا للإدراج والحذف، وصفًا لكل حقل متغير عند التعديل.
    private static List<T_Observer> BuildObserverRows(IEnumerable<ObservedChange> changes, int userId,
        short branchId, short locationId, string location)
    {
        var rows = new List<T_Observer>();
        foreach (var change in changes)
        {
            var tableName = LimitAuditText(change.EntityType.GetTableName(), 50) ?? "غير محدد";
            var actionType = change.State switch
            {
                EntityState.Added => (byte)1,
                EntityState.Modified => (byte)2,
                EntityState.Deleted => (byte)3,
                _ => (byte)0
            };
            if (actionType == 0) continue;

            var keyProperty = change.PrimaryKey.Properties.FirstOrDefault(property =>
                !property.Name.Equals("Branch_ID", StringComparison.OrdinalIgnoreCase)
                && !property.Name.Equals("Location_ID", StringComparison.OrdinalIgnoreCase)
                && (property.Name.Equals("ID", StringComparison.OrdinalIgnoreCase)
                    || property.Name.EndsWith("_ID", StringComparison.OrdinalIgnoreCase)))
                ?? change.PrimaryKey.Properties.FirstOrDefault();
            object? keyValue = keyProperty is null ? null : ReadPropertyValue(change.Entity, keyProperty);
            _ = long.TryParse(Convert.ToString(keyValue, CultureInfo.InvariantCulture), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var actionId);

            // يسجل الإدراج والحذف كسطر واحد للسجل مهما تعددت أعمدته.
            if (actionType is 1 or 3)
            {
                rows.Add(new T_Observer
                {
                    Action_ID = actionId,
                    Action_Date = DateOnly.FromDateTime(DateTime.Today),
                    User_Nam = userId,
                    Action_Type = actionType,
                    Date_Name = tableName,
                    Filed_Name = "السجل كاملًا",
                    Info = BuildObserverInfo(actionType, actionId, change.RecordName),
                    Branch_ID = branchId,
                    Location_ID = locationId,
                    Location = LimitAuditText(location, 200) ?? string.Empty
                });
                continue;
            }

            foreach (var field in change.Values)
            {
                rows.Add(new T_Observer
                {
                    Action_ID = actionId,
                    Action_Date = DateOnly.FromDateTime(DateTime.Today),
                    User_Nam = userId,
                    Action_Type = actionType,
                    Date_Name = tableName,
                    Filed_Name = LimitAuditText(field.Name, 50) ?? "غير محدد",
                    Old_Value = LimitAuditText(field.OldValue, 250),
                    New_Value = LimitAuditText(field.NewValue, 250),
                    Info = BuildObserverInfo(actionType, actionId),
                    Branch_ID = branchId,
                    Location_ID = locationId,
                    Location = LimitAuditText(location, 200) ?? string.Empty
                });
            }
        }
        return rows;
    }

    // يقرأ الحقول حتى بعد أن EF Core علّم السجل المعدل أو المحذوف كمحفوظ.
    private static object? ReadPropertyValue(object entity, IProperty property) => property.PropertyInfo?.GetValue(entity);

    // يلتقط اسم السجل من خصائص الاسم المعروفة، مع إبقاء قيم الحقول الأخرى خارج التفاصيل.
    private static string? ReadAuditRecordName(EntityEntry entry)
    {
        string tableName = entry.Metadata.GetTableName() ?? string.Empty;
        string[] knownNames = tableName.ToUpperInvariant() switch
        {
            "T_BUILD" => ["Build"],
            "T_EMPLOYE" => ["Emp_Name"],
            "T_SYSTEMUSER" => ["User_Name"],
            "T_BENEF" => ["Benef"],
            "T_FURNITURE_TYPE" => ["Furniture_Type"],
            "T_SERVICE_COMPNY" => ["Service_Compny"],
            "T_SEVICE_COMPNY_TYPE" => ["Sevice_Compny_Type"],
            "T_SECTION" => ["Secti"],
            "T_MANAGE" => ["Manag"],
            "T_OWNEDPREMISES_DOCUMENT" or "T_RENTALPREMISES_DOCUMENT" => ["Tit"],
            _ => []
        };
        var nameProperties = entry.Metadata.GetProperties()
            .Where(property => property.ClrType == typeof(string)
                && (property.Name.Equals("Name", StringComparison.OrdinalIgnoreCase)
                    || property.Name.EndsWith("_Name", StringComparison.OrdinalIgnoreCase)
                    || property.Name.EndsWith("Name", StringComparison.OrdinalIgnoreCase)))
            .Select(property => property.Name);

        foreach (var propertyName in knownNames.Concat(nameProperties).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var property = entry.Metadata.FindProperty(propertyName);
            if (property is null || property.Name.Contains("password", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("passwd", StringComparison.OrdinalIgnoreCase)) continue;
            var value = entry.State == EntityState.Deleted
                ? entry.OriginalValues[property.Name]
                : entry.CurrentValues[property.Name];
            if (value is string { Length: > 0 } recordName && !string.IsNullOrWhiteSpace(recordName))
                return LimitAuditText(recordName.Trim(), 100);
        }
        return null;
    }

    // يضمّن الاسم الفعلي للسجل ورقمه عند توفره؛ وإلا يكتفي بوصف العملية والرقم.
    private static string BuildObserverInfo(byte actionType, long actionId, string? recordName = null)
    {
        var namePart = string.IsNullOrWhiteSpace(recordName) ? string.Empty : $" {recordName.Trim()}";
        return LimitAuditText(actionType switch
        {
            1 => $"تم إدخال سجل{namePart} برقم {actionId}.",
            2 => $"تم تعديل بيانات السجل رقم {actionId}.",
            3 => $"تم حذف سجل{namePart} برقم {actionId}.",
            _ => $"عملية على سجل برقم {actionId}."
        }, 250) ?? string.Empty;
    }
    #endregion
}
