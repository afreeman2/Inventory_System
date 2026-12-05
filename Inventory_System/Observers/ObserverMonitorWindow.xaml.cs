#nullable enable
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using Inventory_System.Premises;
using MahApps.Metro.Controls;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Inventory_System.Observers;

public partial class ObserverMonitorWindow : MetroWindow
{
    #region بيانات الشاشة ونماذج العرض
    // يربط أسماء الحقول والقيم المخزنة بواجهات عربية دون تغيير بيانات الجدول.
    private sealed record LookupChoice(object Id, string Name);
    private sealed record ObserverLog(long LogRowId, long ActionId, DateOnly ActionDate, int UserId,
        string UserName, byte ActionType, string DataName, string FieldName,
        string? OldValue, string? NewValue, string? StoredInfo, string Location);
    private sealed record ObserverRow(DateOnly ActionDate, string UserName,
        string ActionType, string DataName, string FieldName, string? OldValue, string? NewValue,
        string? Info, string Location);

    private static readonly IReadOnlyDictionary<string, string> DataNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["T_Inventory_Locations"] = "مواقع الحصر", ["T_OwnedPremises"] = "المقرات المملوكة",
        ["T_RentalPremises"] = "المقرات المؤجرة", ["T_Furniture"] = "حصر الأثاث",
        ["T_Furniture_List"] = "بنود الأثاث", ["T_Furniture_Type"] = "أنواع الأثاث",
        ["T_furniture_Class"] = "فئات الأثاث", ["T_SystemUser"] = "مستخدمو المنظومة",
        ["T_Benef"] = "المستفيدون", ["T_Locations"] = "المواقع", ["T_Branch"] = "الفروع",
        ["T_Manage"] = "الإدارات", ["T_Section"] = "الأقسام", ["T_Service_Compny"] = "شركات الخدمات",
        ["T_Sevice_Compny_Type"] = "أنواع التعاقد", ["T_insu_Compny"] = "شركات التأمين",
        ["T_instu_Type"] = "أنواع التأمين", ["T_Observer"] = "مراقبة المنظومة"
    };

    private bool loading;
    private readonly int branchId = App.location?.Branch_ID ?? 0;
    private readonly int locationId = App.location?.Location_ID ?? 0;
    private readonly string locationName = App.location?.Location ?? string.Empty;

    public ObserverMonitorWindow()
    {
        InitializeComponent();
    }

    // يستخدم اتصال قاعدة بيانات جلسة الدخول الحالية لكل استعلامات المراقبة.
    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options
            ?? throw new InvalidOperationException("إعداد الاتصال بقاعدة البيانات غير جاهز."));
    }
    #endregion

    #region تحميل خيارات المستخدمين ونوع البيانات
    // يحمّل قوائم المرشحات ثم يعرض أحدث تغييرات الموقع الحالي.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        FitInsideOwner();
        if (branchId == 0 || string.IsNullOrWhiteSpace(locationName))
        {
            StatusText.Text = "لا يوجد فرع وموقع صالحان لجلسة الدخول الحالية.";
            return;
        }

        try
        {
            await LoadChoicesAsync();
            await SearchAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تحميل سجل المراقبة.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر تحميل مراقب المنظومة",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يحد النافذة إلى مساحة مريحة داخل الرئيسية مع احترام تحجيم Windows.
    private void FitInsideOwner()
    {
        double workAreaWidth = SystemParameters.WorkArea.Width;
        double workAreaHeight = SystemParameters.WorkArea.Height;
        double ownerWidth = Owner is { ActualWidth: > 0 } ? Owner.ActualWidth : workAreaWidth;
        double ownerHeight = Owner is { ActualHeight: > 0 } ? Owner.ActualHeight : workAreaHeight;
        MaxWidth = Math.Max(1, Math.Min(ownerWidth, workAreaWidth) * 0.96);
        MaxHeight = Math.Max(1, Math.Min(ownerHeight, workAreaHeight) * 0.92);
        MinWidth = Math.Min(MinWidth, MaxWidth);
        MinHeight = Math.Min(MinHeight, MaxHeight);
        Width = MaxWidth;
        Height = MaxHeight;
        // يعيد تمركز النافذة بعد تقليصها داخل حدود النافذة الرئيسية.
        if (Owner is not null)
        {
            Left = Owner.Left + (ownerWidth - Width) / 2;
            Top = Owner.Top + (ownerHeight - Height) / 2;
        }
    }

    // يعرض أسماء المستخدمين وأنواع البيانات المسجلة دون نقل بيانات من فروع أخرى.
    private async Task LoadChoicesAsync()
    {
        await using var db = OpenContext();
        var users = await db.T_SystemUsers.AsNoTracking()
            .Where(x => x.Branch_ID == branchId && x.Location == locationName)
            .OrderBy(x => x.User_Name).Select(x => new LookupChoice(x.User_ID, x.User_Name)).ToListAsync();
        UserChoice.ItemsSource = new[] { new LookupChoice(0, "كل المستخدمين") }.Concat(users).ToList();
        UserChoice.SelectedIndex = 0;

        var names = await ObserverQuery(db).Select(x => x.Date_Name).Distinct().OrderBy(x => x).ToListAsync();
        DataChoice.ItemsSource = new[] { new LookupChoice(string.Empty, "كل أنواع البيانات") }
            .Concat(names.Select(name => new LookupChoice(name, DisplayDataName(name)))).ToList();
        DataChoice.SelectedIndex = 0;
        await LoadFieldChoicesAsync(db, null);
    }

    // يعيد قائمة الحقول المرتبطة بنوع البيانات المختار لتسهيل التصفية الدقيقة.
    private async Task LoadFieldChoicesAsync(Cont_maintContext db, string? dataName)
    {
        var query = ObserverQuery(db);
        if (!string.IsNullOrWhiteSpace(dataName)) query = query.Where(x => x.Date_Name == dataName);
        var fields = await query.Select(x => x.Filed_Name).Distinct().OrderBy(x => x).ToListAsync();
        FieldChoice.ItemsSource = new[] { new LookupChoice(string.Empty, "كل الحقول") }
            .Concat(fields.Select(field => new LookupChoice(field, field))).ToList();
        FieldChoice.SelectedIndex = 0;
    }

    // يحافظ على نطاق الفرع والموقع في كل عمليات القراءة الخاصة بالشاشة.
    private IQueryable<T_Observer> ObserverQuery(Cont_maintContext db) => db.T_Observers.AsNoTracking()
        .Where(x => x.Branch_ID == branchId && x.Location_ID == locationId && x.Location == locationName);

    private async void DataChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || loading) return;
        try
        {
            await using var db = OpenContext();
            await LoadFieldChoicesAsync(db, DataChoice.SelectedValue as string);
        }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تحميل حقول نوع البيانات المحدد.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر تحميل المرشحات",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    #endregion

    #region تطبيق مرشحات سجل المنظومة
    // يطبق مرشحات المستخدم والتاريخ والجدول والعملية والحقل على T_Observer.
    private async Task SearchAsync()
    {
        if (loading) return;
        loading = true;
        try
        {
            await using var db = OpenContext();
            var query = ObserverQuery(db);
            if (UserChoice.SelectedValue is int userId && userId != 0)
                query = query.Where(x => x.User_Nam == userId);
            if (FromDate.EditValue is DateTime from)
            {
                var date = DateOnly.FromDateTime(from);
                query = query.Where(x => x.Action_Date >= date);
            }
            if (ToDate.EditValue is DateTime to)
            {
                var date = DateOnly.FromDateTime(to);
                query = query.Where(x => x.Action_Date <= date);
            }
            if (DataChoice.SelectedValue is string { Length: > 0 } dataName)
                query = query.Where(x => x.Date_Name == dataName);
            if (ActionChoice.SelectedValue is not null
                && byte.TryParse(Convert.ToString(ActionChoice.SelectedValue, CultureInfo.InvariantCulture), out var actionType))
                query = query.Where(x => x.Action_Type == actionType);
            if (FieldChoice.SelectedValue is string { Length: > 0 } fieldName)
                query = query.Where(x => x.Filed_Name == fieldName);

            var userQuery = db.T_SystemUsers.AsNoTracking();
            var records = await (from audit in query
                                 join user in userQuery
                                     on new { UserId = audit.User_Nam, audit.Branch_ID }
                                     equals new { UserId = user.User_ID, user.Branch_ID } into matchedUsers
                                 from user in matchedUsers.DefaultIfEmpty()
                                 orderby audit.Action_Date descending, audit.ID descending
                                 select new
                                 {
                                     audit.ID, audit.Action_ID, audit.Action_Date, audit.User_Nam,
                                     UserName = user == null ? null : user.User_Name,
                                     audit.Action_Type, audit.Date_Name, audit.Filed_Name,
                                     audit.Old_Value, audit.New_Value, audit.Info
                                 }).Take(5000).ToListAsync();
            var visibleLogs = CollapseWholeRecordOperations(records.Select(log => new ObserverLog(
                log.ID, log.Action_ID, log.Action_Date, log.User_Nam,
                string.IsNullOrWhiteSpace(log.UserName) ? $"مستخدم {log.User_Nam}" : log.UserName,
                log.Action_Type, log.Date_Name, log.Filed_Name, log.Old_Value, log.New_Value, log.Info, locationName)).ToList());
            AuditGrid.ItemsSource = visibleLogs.Select(log => new ObserverRow(log.ActionDate,
                log.UserName, ActionName(log.ActionType), DisplayDataName(log.DataName), log.FieldName,
                log.OldValue, log.NewValue, OperationDetails(log.ActionType, log.ActionId, log.StoredInfo), log.Location)).ToList();
            CountText.Text = $"{visibleLogs.Count:N0} سجل";
            StatusText.Text = records.Count == 5000
                ? "عُرض أول 5000 سجل من النتائج؛ أضف مرشحات لتحديد المطلوب."
                : "تم تحديث نتائج مراقبة المنظومة.";
        }
        finally { loading = false; }
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        try { await SearchAsync(); }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تنفيذ البحث في سجل المنظومة.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر البحث في سجل المنظومة",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يمسح خيارات التصفية ويفتح السجل من جديد بالنطاق الحالي.
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        loading = true;
        try
        {
            UserChoice.SelectedIndex = 0;
            FromDate.EditValue = null;
            ToDate.EditValue = null;
            DataChoice.SelectedIndex = 0;
            ActionChoice.SelectedIndex = 0;
            await using var db = OpenContext();
            await LoadFieldChoicesAsync(db, null);
        }
        catch (Exception ex)
        {
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر مسح المرشحات",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loading = false; }
        await Search_ClickAsync();
    }

    private async Task Search_ClickAsync()
    {
        try { await SearchAsync(); }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تحديث سجل المنظومة.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر البحث في سجل المنظومة",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يدمج الإدراج والحذف التاريخيين في العرض إذا لم تظهر الحقول تكرار عمليتين منفصلتين.
    private static List<ObserverLog> CollapseWholeRecordOperations(List<ObserverLog> logs)
    {
        var visible = logs.Where(log => log.ActionType != 1 && log.ActionType != 3).ToList();
        var wholeRecord = logs.Where(log => log.ActionType is 1 or 3)
            .GroupBy(log => new { log.ActionDate, log.UserId, log.ActionType, log.DataName, log.ActionId, log.StoredInfo });

        foreach (var group in wholeRecord)
        {
            var items = group.OrderBy(log => log.LogRowId).ToList();
            bool fieldsIdentifyOneHistoricalOperation = items.Count == 1
                || items.Select(log => log.FieldName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == items.Count;
            if (fieldsIdentifyOneHistoricalOperation)
            {
                var first = items[0];
                visible.Add(first with { FieldName = "السجل كاملًا", OldValue = null, NewValue = null });
            }
            else
            {
                // إذا تكرر اسم الحقل يحتفظ العرض بكل صف كي لا يدمج عمليتين محتملتين.
                visible.AddRange(items.Select(log => log with { FieldName = "السجل كاملًا", OldValue = null, NewValue = null }));
            }
        }

        return visible.OrderByDescending(log => log.ActionDate).ThenByDescending(log => log.LogRowId).ToList();
    }

    // يعرض الاسم الفعلي للسجل المحفوظ في تفاصيله، ويترك الاسم القديم غير المتوفر فارغًا.
    private static string OperationDetails(byte type, long actionId, string? storedInfo)
    {
        if (type is 1 or 3)
        {
            var prefix = type == 1 ? "تم إدخال سجل" : "تم حذف سجل";
            var legacyDetails = type == 1
                ? $"تم إدخال سجل بيانات برقم {actionId}."
                : $"تم حذف سجل بيانات برقم {actionId}.";
            if (!string.IsNullOrWhiteSpace(storedInfo)
                && !storedInfo.Equals(legacyDetails, StringComparison.Ordinal)
                && storedInfo.StartsWith(prefix, StringComparison.Ordinal)
                && storedInfo.EndsWith($"برقم {actionId}.", StringComparison.Ordinal))
                return storedInfo;
            return $"{prefix} برقم {actionId}.";
        }

        return type == 2
            ? $"تم تعديل بيانات السجل رقم {actionId}."
            : $"عملية على سجل برقم {actionId}.";
    }

    private static string ActionName(byte type) => type switch
    {
        1 => "إدراج", 2 => "تعديل", 3 => "حذف", _ => $"عملية {type}"
    };

    private static string DisplayDataName(string? name) => string.IsNullOrWhiteSpace(name)
        ? "غير محدد"
        : DataNames.TryGetValue(name, out var arabic) ? arabic : name;
    #endregion

    #region إغلاق شاشة المراقبة
    // يغلق الشاشة بعد السماح بـ Escape أو زر الإغلاق الظاهر.
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    #endregion
}
