using Inventory_System.Models;
using Inventory_System.dbContext;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Threading;
using System.Threading.Tasks;

namespace Inventory_System.support_Data;

internal static class InventoryLocationRenameService
{
    #region إعادة تسمية الموقع مع الحفاظ على سجلاته المرتبطة
    // يحدّث اسم الموقع في جداول النطاق داخل معاملة واحدة، لأن الاسم جزء من مفاتيح الربط.
    private const string RenameLocationSql = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;

        DECLARE @LocationTables TABLE
        (
            ObjectId int NOT NULL PRIMARY KEY,
            SchemaName sysname NOT NULL,
            TableName sysname NOT NULL
        );

        INSERT INTO @LocationTables (ObjectId, SchemaName, TableName)
        SELECT t.object_id, s.name, t.name
        FROM sys.tables AS t
        INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        WHERE t.is_ms_shipped = 0
          AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'Location' AND c.is_computed = 0)
          AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'Location_ID' AND c.is_computed = 0)
          AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'Branch_ID' AND c.is_computed = 0);

        IF NOT EXISTS (SELECT 1 FROM @LocationTables WHERE TableName = N'T_Locations')
            THROW 51001, N'لم يتم العثور على جدول المواقع في قاعدة البيانات.', 1;

        DECLARE @LocationForeignKeys TABLE
        (
            ObjectId int NOT NULL PRIMARY KEY,
            SchemaName sysname NOT NULL,
            TableName sysname NOT NULL,
            ConstraintName sysname NOT NULL,
            WasDisabled bit NOT NULL,
            WasNotTrusted bit NOT NULL
        );

        INSERT INTO @LocationForeignKeys (ObjectId, SchemaName, TableName, ConstraintName, WasDisabled, WasNotTrusted)
        SELECT fk.object_id, ps.name, pt.name, fk.name, fk.is_disabled, fk.is_not_trusted
        FROM sys.foreign_keys AS fk
        INNER JOIN sys.tables AS pt ON pt.object_id = fk.parent_object_id
        INNER JOIN sys.schemas AS ps ON ps.schema_id = pt.schema_id
        WHERE EXISTS (SELECT 1 FROM @LocationTables t WHERE t.ObjectId = fk.parent_object_id)
           OR EXISTS (SELECT 1 FROM @LocationTables t WHERE t.ObjectId = fk.referenced_object_id);

        DECLARE @Schema sysname, @Table sysname, @Constraint sysname, @WasDisabled bit, @WasNotTrusted bit;
        DECLARE @Statement nvarchar(max);
        DECLARE @LocationRowsUpdated int = 0;
        DECLARE LocationForeignKeyCursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT SchemaName, TableName, ConstraintName, WasDisabled, WasNotTrusted
            FROM @LocationForeignKeys
            WHERE WasDisabled = 0;

        OPEN LocationForeignKeyCursor;
        FETCH NEXT FROM LocationForeignKeyCursor INTO @Schema, @Table, @Constraint, @WasDisabled, @WasNotTrusted;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @Statement = N'ALTER TABLE ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table)
                + N' NOCHECK CONSTRAINT ' + QUOTENAME(@Constraint) + N';';
            EXEC sys.sp_executesql @Statement;
            FETCH NEXT FROM LocationForeignKeyCursor INTO @Schema, @Table, @Constraint, @WasDisabled, @WasNotTrusted;
        END;
        CLOSE LocationForeignKeyCursor;
        DEALLOCATE LocationForeignKeyCursor;

        DECLARE LocationTableCursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT SchemaName, TableName FROM @LocationTables;
        OPEN LocationTableCursor;
        FETCH NEXT FROM LocationTableCursor INTO @Schema, @Table;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            IF @Table = N'T_Locations'
                SET @Statement = N'UPDATE ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table)
                    + N' SET [Location] = @NewName, [Date_Modify] = @ModifiedDate'
                    + N' WHERE [Branch_ID] = @BranchId AND [Location_ID] = @LocationId AND [Location] = @OldName;'
                    + N' SET @Rows = @@ROWCOUNT;';
            ELSE
                SET @Statement = N'UPDATE ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table)
                    + N' SET [Location] = @NewName'
                    + N' WHERE [Branch_ID] = @BranchId AND [Location_ID] = @LocationId AND [Location] = @OldName;';

            IF @Table = N'T_Locations'
                EXEC sys.sp_executesql @Statement,
                    N'@OldName nvarchar(200), @NewName nvarchar(200), @LocationId int, @BranchId int, @ModifiedDate date, @Rows int OUTPUT',
                    @OldName = @OldName, @NewName = @NewName, @LocationId = @LocationId,
                    @BranchId = @BranchId, @ModifiedDate = @ModifiedDate, @Rows = @LocationRowsUpdated OUTPUT;
            ELSE
                EXEC sys.sp_executesql @Statement,
                    N'@OldName nvarchar(200), @NewName nvarchar(200), @LocationId int, @BranchId int, @ModifiedDate date',
                    @OldName = @OldName, @NewName = @NewName, @LocationId = @LocationId,
                    @BranchId = @BranchId, @ModifiedDate = @ModifiedDate;
            FETCH NEXT FROM LocationTableCursor INTO @Schema, @Table;
        END;
        CLOSE LocationTableCursor;
        DEALLOCATE LocationTableCursor;

        IF @LocationRowsUpdated <> 1
            THROW 51002, N'لم يعد الموقع المحدد موجودًا أو لم يتم تحديثه.', 1;

        -- يحدّث اسم الموقع النصي في حسابات المستخدمين التي لا تحمل Location_ID.
        UPDATE [dbo].[T_SystemUser] SET [Location] = @NewName
        WHERE [Branch_ID] = @BranchId AND [Location] = @OldName;

        DECLARE LocationRestoreCursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT SchemaName, TableName, ConstraintName, WasNotTrusted
            FROM @LocationForeignKeys
            WHERE WasDisabled = 0;
        OPEN LocationRestoreCursor;
        FETCH NEXT FROM LocationRestoreCursor INTO @Schema, @Table, @Constraint, @WasNotTrusted;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            IF @WasNotTrusted = 0
                SET @Statement = N'ALTER TABLE ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table)
                    + N' WITH CHECK CHECK CONSTRAINT ' + QUOTENAME(@Constraint) + N';';
            ELSE
                SET @Statement = N'ALTER TABLE ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table)
                    + N' CHECK CONSTRAINT ' + QUOTENAME(@Constraint) + N';';
            EXEC sys.sp_executesql @Statement;
            FETCH NEXT FROM LocationRestoreCursor INTO @Schema, @Table, @Constraint, @WasNotTrusted;
        END;
        CLOSE LocationRestoreCursor;
        DEALLOCATE LocationRestoreCursor;
        """;

    // يمنع الاسم المكرر ويتحقق من السجل ثم يغيّر مفتاح الاسم ومراجع الموقع ذريًا.
    internal static async Task RenameAsync(Cont_maintContext db, T_Location location,
        string newName, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        bool locationExists = await db.T_Locations.IgnoreQueryFilters().AsNoTracking().AnyAsync(item =>
            item.Branch_ID == location.Branch_ID && item.Location_ID == location.Location_ID
            && item.Location == location.Location, cancellationToken);
        if (!locationExists)
            throw new InvalidOperationException("لم يعد الموقع موجودًا. حدّث الشاشة وأعد المحاولة.");

        bool duplicate = await db.T_Locations.IgnoreQueryFilters().AsNoTracking().AnyAsync(item =>
            item.Branch_ID == location.Branch_ID && item.Location == newName
            && item.Location_ID != location.Location_ID, cancellationToken);
        if (duplicate)
            throw new InvalidOperationException("يوجد موقع آخر بهذا الاسم في الفرع نفسه.");

        // يعيد فحص القيود بعد تعديل كل المفاتيح التابعة قبل اعتماد المعاملة.
        object[] parameters =
        [
            new SqlParameter("@OldName", SqlDbType.NVarChar, 200) { Value = location.Location },
            new SqlParameter("@NewName", SqlDbType.NVarChar, 200) { Value = newName },
            new SqlParameter("@LocationId", SqlDbType.Int) { Value = location.Location_ID },
            new SqlParameter("@BranchId", SqlDbType.Int) { Value = location.Branch_ID },
            new SqlParameter("@ModifiedDate", SqlDbType.Date) { Value = DateTime.Today }
        ];
        await db.Database.ExecuteSqlRawAsync(RenameLocationSql, parameters, cancellationToken);

        // يسجل تغيير المفتاح النصي للموقع يدويًا لأن أمر SQL يعدّل عدة جداول خارج ChangeTracker.
        db.T_Observers.Add(Cont_maintContext.CreateManualObserverRecord(2, "T_Locations",
            location.Location_ID, "Location", location.Location, newName, "تعديل تسمية الموقع", newName));
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }
    #endregion
}


