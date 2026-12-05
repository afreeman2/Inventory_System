using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Inventory_System.Furniture;

// نماذج عرض مستقلة عن كيانات EF حتى تبقى الشاشة واضحة ولا تعدّل قاعدة البيانات قبل الحفظ.
internal sealed record FurnitureLocationChoice(int Id, string Name)
{
    // يوفر اسم المقر المطبّع لمرشح البحث العربي في قوائم التقارير.
    public string SearchName => Inventory_System.converts.ArabicGridSearch.Normalize(Name);
}
// خيار الإدارة أو الوحدة يحتفظ بالاسم الأصلي للعرض ونسخة مطبّعة للبحث العربي في DevExpress.
internal sealed record FurnitureLookupChoice(short Id, string Name)
{
    public string SearchName => Inventory_System.converts.ArabicGridSearch.Normalize(Name);
}
internal sealed record FurnitureClassChoice(int Id, string Name, int Percentage);
internal sealed record FurnitureTypeChoice(int Id, string Name, string Barcode, int ClassId, string ClassName)
{
    // يحتفظ باسم الصنف الأصلي للعرض ويقدّم نسخة عربية موحّدة لبحث البداية.
    public string SearchName => Inventory_System.converts.ArabicGridSearch.Normalize(Name);
}
internal sealed record FurnitureCatalogRow(int ClassId, int TypeId, string Name, string Barcode, string ClassName, int Percentage) : INotifyPropertyChanged
{
    private bool isSelected;

    #region قيم البحث في الجدول
    // نطبّع النص للبحث فقط، مع عرض الأسماء الأصلية في الجدول.
    public string SearchName => Inventory_System.converts.ArabicGridSearch.Normalize(Name);
    public string SearchClassName => Inventory_System.converts.ArabicGridSearch.Normalize(ClassName);
    #endregion

    #region اختيار الطباعة وبيانات ترويسة القائمة
    // يحتفظ بالتحديد عند تصفية القائمة حتى تطبع الأصناف التي اختارها المستخدم.
    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (isSelected == value) return;
            isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    // يحتفظ بنص الترميز الذي تدخله شاشة الأنواع ويعرضه عمود القائمة.
    public string TypeCode { get; init; } = string.Empty;
    // بيانات الجهة المطبوعة في ترويسة قائمة الأنواع.
    public string BranchName { get; init; } = string.Empty;
    public string DepartmentName { get; init; } = string.Empty;
    public string UnitName { get; init; } = string.Empty;
    public string UnitHead { get; init; } = string.Empty;
    #endregion
}
internal sealed record FurnitureRecordRow(long Id, int? BuildingId, string Building, DateOnly? Date, string DateText,
    string Description, int LineCount, long Quantity)
{
    // يحمل الرأس تفاصيله لعرضها مباشرة أسفل السجل في الجدول الرئيسي.
    public IReadOnlyList<FurnitureDetailRow> Details { get; init; } = [];

    #region نصوص البحث العربية لسجل الحصر
    // يهيئ النصوص للبحث دون تغيير البيانات التي تظهر للمستخدم.
    public string SearchName => Inventory_System.converts.ArabicGridSearch.Normalize(Building);
    public string SearchContent => Inventory_System.converts.ArabicGridSearch.Normalize(string.Join(" ",
        new[] { Id.ToString(), DateText, Description }
            .Concat(Details.SelectMany(x => new[] { x.Management, x.Section, x.Type, x.Notes }))));
    #endregion
}

internal sealed record FurnitureDetailRow(long RecordId, long Id, int TypeId, short ManagementId, short SectionId,
    string Type, string Management, string Section, long Count, string Notes);

// صف مسطح لواجهة التقارير؛ يجمع الرأس وبند الأثاث للفرز والطباعة دون ربط الواجهة بكيانات EF.
internal sealed record FurnitureReportRow(long RecordId, string DateText, string Building, string Description,
    string Management, string Section, string Type, long Count, string Notes)
{
    #region حقول ربط قوالب تقارير الأثاث
    // توفر المفاتيح والأسماء التي تعتمد عليها مجموعات القوالب المصممة مسبقًا.
    public int? BuildingId { get; init; }
    public int BranchId { get; init; }
    public string BranchName { get; init; } = string.Empty;
    public int TypeId { get; init; }
    public short ManagementId { get; init; }
    public short SectionId { get; init; }
    public string DepartmentName { get; init; } = string.Empty;
    public string UnitName { get; init; } = string.Empty;
    public string DepartmentHead { get; init; } = string.Empty;
    public string UnitHead { get; init; } = string.Empty;
    #endregion
}

// يمثل رأس كشف أثاث واحدًا مع بنوده، ليظهر كل كشف كمجموعة تفاصيل مستقلة داخل مجموعة الفرع.
internal sealed record BranchFurnitureReportRow(long RecordId, int BranchId, string BranchName, string DateText,
    string Building, string Description, int LineCount, long Quantity, IReadOnlyList<BranchFurnitureReportDetailRow> Details)
{
    // يحفظ مفتاح المقر لربط مستوى المبنى في قالب تقارير الفروع.
    public int? BuildingId { get; init; }
}

// يمثل سطر صنف واحدًا يظهر داخل تفاصيل كشف الأثاث.
internal sealed record BranchFurnitureReportDetailRow(string Management, string Section, string Type, long Count, string Notes);

// تمثل مسودة سطر الحصر وتبلغ الجدول عند تغيير العدد أو الملاحظات.
internal sealed class FurnitureDetailDraft : INotifyPropertyChanged
{
    #region خصائص بند الحصر القابلة للتعديل وإشعار الجدول
    private long count;
    private string notes = "";
    private int typeId;
    private short managementId;
    private short sectionId;
    private string type = "";
    private string management = "";
    private string section = "";

    public long? Id { get; init; }
    public int TypeId { get => typeId; set => SetValue(ref typeId, value); }
    public short ManagementId { get => managementId; set => SetValue(ref managementId, value); }
    public short SectionId { get => sectionId; set => SetValue(ref sectionId, value); }
    public string Type { get => type; set => SetValue(ref type, value); }
    public string Management { get => management; set => SetValue(ref management, value); }
    public string Section { get => section; set => SetValue(ref section, value); }

    public long Count
    {
        get => count;
        set => SetValue(ref count, value);
    }

    public string Notes
    {
        get => notes;
        set => SetValue(ref notes, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // يوحّد تحديث خصائص السطر حتى تظهر تغييرات الصنف وموقعه وكمّيته في الجدول فورًا.
    private void SetValue<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
    #endregion
}

internal sealed record FurnitureRecordDraft(long? Id, int BuildingId, DateOnly Date, string Description,
    IReadOnlyList<FurnitureDetailDraft> Details);
