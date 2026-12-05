using System.Globalization;
using System.Windows;
using System.Windows.Input;
using DevExpress.Data.Filtering;
using DevExpress.Xpf.Editors.Helpers;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.dbContext;
using Inventory_System.DatabContext;
using Inventory_System.Models;
using Inventory_System.Premises;
using Inventory_System.reports;
using Inventory_System.support_Data;
using MahApps.Metro.Controls;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Furniture;

public partial class FurnitureReportsWindow : MetroWindow
{
    #region حالة شاشة التقارير والنطاق
    private readonly FurnitureDataStore store;
    private readonly List<FurnitureLocationChoice> locations = [];
    private readonly List<T_Manage> managements = [];
    private readonly List<FurnitureTypeChoice> types = [];
    private List<FurnitureReportRow> reportRows = [];
    private List<FurnitureRecordRow> reportRecords = [];
    private XtraReport? printReport;
    private int sectionLoadVersion;
    private bool loadingChoices;
    private bool loadingSections;
    private bool busy;
    private bool closed;

    private bool CanViewReports => !closed && PremisesSection.User?.forfut == true && App.location is not null;

    public FurnitureReportsWindow() : this(OpenContext) { }

    internal FurnitureReportsWindow(Func<Cont_maintContext> createContext)
    {
        var location = App.location ?? throw new InvalidOperationException("اختر موقع الدخول أولًا.");
        store = new FurnitureDataStore(createContext, new ServiceScope(location.Branch_ID, location.Location_ID, location.Location));
        InitializeComponent();
        ReportGrid.ItemsSource = reportRecords;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; ++sectionLoadVersion; ReleasePrint(); };
    }

    // يهيئ اتصال EF بالطريقة نفسها التي تستخدمها نافذة حصر الأثاث.
    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options ?? throw new InvalidOperationException("إعداد الاتصال غير جاهز."));
    }
    #endregion

    #region تحميل قوائم التقرير ومعايير البحث العربي
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewReports)
        {
            UiMessages.Show(this, "صلاحية تقارير الأثاث", "لا تملك صلاحية عرض تقارير حصر الأثاث.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }
        await LoadChoicesAsync();
    }

    // يحمّل خيارات المرشحات من نطاق الفرع والموقع المسجلين فقط.
    private async Task LoadChoicesAsync()
    {
        loadingChoices = true;
        try
        {
            locations.Clear(); locations.AddRange(await store.LoadLocationsAsync());
            managements.Clear(); managements.AddRange(await store.LoadManagementsAsync());
            types.Clear(); types.AddRange(await store.LoadTypesAsync());
            var allSections = await store.LoadSectionsAsync(null);
            BuildingChoice.ItemsSource = locations;
            ManagementChoice.ItemsSource = managements.Select(x => new FurnitureLookupChoice(x.Manag_ID, x.Manag)).ToList();
            TypeChoice.ItemsSource = types;
            SectionChoice.ItemsSource = allSections.Select(x => new FurnitureLookupChoice(x.Secti_ID, x.Secti)).ToList();
            ApplyFilterStates();
            StatusText.Text = "اختر معايير التقرير ثم اضغط بحث؛ ترك المقر فارغًا يعرض جميع المقرات.";
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل معايير التقارير", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loadingChoices = false; }
    }

    // يبحث في أسماء الإدارة والوحدة والصنف والمقر بعد توحيد صور الحروف العربية.
    private void ArabicLookup_SubstituteDisplayFilter(object sender, SubstituteDisplayFilterEventArgs e)
    {
        string normalized = ArabicGridSearch.Normalize(e.DisplayText);
        if (normalized.Length == 0) return;
        e.DisplayFilter = new FunctionOperator(FunctionOperatorType.StartsWith,
            new OperandProperty(nameof(FurnitureLookupChoice.SearchName)), new OperandValue(normalized));
        e.Handled = true;
    }

    // يحمّل أقسام الإدارة المختارة ويمنع نتائج تحميل قديم من استبدال القائمة الحالية.
    private async void Management_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingChoices || loadingSections) return;
        SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        SectionChoice.EditValue = null;
        short? managementId = ManagementChoice.EditValue is short selectedId ? selectedId : null;

        int version = ++sectionLoadVersion;
        loadingSections = true;
        try
        {
            var choices = await store.LoadSectionsAsync(managementId);
            short? currentId = ManagementChoice.EditValue is short currentSelection ? currentSelection : null;
            if (closed || version != sectionLoadVersion || currentId != managementId) return;
            SectionChoice.ItemsSource = choices.Select(x => new FurnitureLookupChoice(x.Secti_ID, x.Secti)).ToList();
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل الأقسام", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loadingSections = false; }
    }
    #endregion

    #region تنفيذ البحث وتحديث مؤشرات النتائج
    // يتحقق من المدة ثم يعرض البنود المطابقة لمعايير المستخدم في الجدول.
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanViewReports) return;
        FieldFeedback.Clear(FromDate); FieldFeedback.Clear(ToDate);
        bool filterByDate = DateFilterCheck.IsChecked == true;
        DateOnly? from = filterByDate && FromDate.EditValue is DateTime fromValue ? DateOnly.FromDateTime(fromValue) : null;
        DateOnly? to = filterByDate && ToDate.EditValue is DateTime toValue ? DateOnly.FromDateTime(toValue) : null;
        if (filterByDate && from.HasValue && to.HasValue && from.Value > to.Value)
        {
            FieldFeedback.Reject(FromDate, "تاريخ بداية التقرير يجب أن يسبق تاريخ النهاية.");
            StatusText.Text = "تحقق من ترتيب تاريخ البداية والنهاية.";
            return;
        }

        busy = true;
        PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ البحث في بنود الحصر...";
        try
        {
            int? buildingId = BuildingFilterCheck.IsChecked == true && BuildingChoice.EditValue is int b ? b : null;
            int? typeId = TypeFilterCheck.IsChecked == true && TypeChoice.EditValue is int t ? t : null;
            short? managementId = ManagementFilterCheck.IsChecked == true && ManagementChoice.EditValue is short m ? m : null;
            short? sectionId = SectionFilterCheck.IsChecked == true && SectionChoice.EditValue is short s ? s : null;
            reportRows = await store.SearchReportAsync(buildingId, from, to, typeId, managementId, sectionId);
            if (closed) return;
            reportRecords = BuildReportRecords(reportRows);
            ReportGrid.ItemsSource = reportRecords;
            RefreshSummary();
            PrintButton.IsEnabled = reportRows.Count > 0;
            StatusText.Text = reportRows.Count == 0
                ? "لا توجد بنود حصر تطابق المعايير المحددة."
                : $"تم العثور على {reportRows.Count:N0} بندًا. استخدم رؤوس الجدول للفرز والتصفية.";
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تنفيذ تقرير الأثاث", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يعيد إحصاءات التقرير من الصفوف نفسها كي تطابق الأرقام الظاهرة في الجدول والطباعة.
    private void RefreshSummary()
    {
        RowsCountText.Text = reportRows.Count.ToString("N0", CultureInfo.CurrentCulture);
        TypesCountText.Text = reportRows.Select(row => row.Type).Distinct(StringComparer.Ordinal).Count()
            .ToString("N0", CultureInfo.CurrentCulture);
        QuantityTotalText.Text = reportRows.Sum(row => row.Count).ToString("N0", CultureInfo.CurrentCulture);
    }

    // يجمع البنود في رؤوس حصر مستقلة ويضع تفاصيل كل حصر أسفل بطاقته.
    private static List<FurnitureRecordRow> BuildReportRecords(IReadOnlyList<FurnitureReportRow> rows) => rows
        .GroupBy(row => row.RecordId)
        .Select(group =>
        {
            FurnitureReportRow first = group.First();
            var details = group.Select(row => new FurnitureDetailRow(row.RecordId, 0, 0, 0, 0,
                row.Type, row.Management, row.Section, row.Count, row.Notes)).ToList();
            return new FurnitureRecordRow(first.RecordId, null, first.Building, null, first.DateText,
                first.Description, group.Select(row => row.Type).Distinct(StringComparer.Ordinal).Count(),
                group.Sum(row => row.Count)) { Details = details };
        })
        .ToList();

    // يمسح معايير البحث والنتائج ليبدأ التقرير من حالة فارغة.
    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ++sectionLoadVersion;
        BuildingChoice.EditValue = null;
        FromDate.EditValue = null;
        ToDate.EditValue = null;
        TypeChoice.EditValue = null;
        ManagementChoice.EditValue = null;
        SectionChoice.EditValue = null;
        SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        reportRows = [];
        reportRecords = [];
        ReportGrid.ItemsSource = reportRecords;
        RowsCountText.Text = TypesCountText.Text = QuantityTotalText.Text = "—";
        PrintButton.IsEnabled = false;
        FieldFeedback.Clear(FromDate); FieldFeedback.Clear(ToDate);
        StatusText.Text = "تم مسح المعايير والنتائج.";
    }

    // يفعّل كل معيار على حدة ويبقي قيمته المختارة محفوظة عند إلغاء تحديد مربعه.
    private void FilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        ApplyFilterStates();
        bool anyEnabled = BuildingFilterCheck.IsChecked == true || DateFilterCheck.IsChecked == true
            || TypeFilterCheck.IsChecked == true || ManagementFilterCheck.IsChecked == true
            || SectionFilterCheck.IsChecked == true;
        StatusText.Text = anyEnabled
            ? "تم تحديث خيارات الفلترة؛ اضغط بحث لتطبيق المرشحات المفعلة فقط."
            : "كل الفلاتر معطلة؛ اضغط بحث لعرض جميع بنود الحصر ضمن موقع الدخول.";
    }

    // يربط كل مربع اختيار بحقول معيار التقرير المقابل له.
    private void ApplyFilterStates()
    {
        BuildingChoice.IsEnabled = BuildingFilterCheck.IsChecked == true;
        FromDate.IsEnabled = ToDate.IsEnabled = DateFilterCheck.IsChecked == true;
        TypeChoice.IsEnabled = TypeFilterCheck.IsChecked == true;
        ManagementChoice.IsEnabled = ManagementFilterCheck.IsChecked == true;
        SectionChoice.IsEnabled = SectionFilterCheck.IsChecked == true;
    }
    #endregion

    #region معاينة التقرير والطباعة
    // ينشئ تقرير DevExpress من نتائج البحث الحالية ثم يفتحه في لوحة المعاينة.
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (reportRows.Count == 0) return;
        try
        {
            ReleasePrint();
            string templateName = (PrintModeChoice.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string
                ?? "Furniture_ge.repx";
            // عند اختيار وضع الإدارة أو القسم يحدد مرشح القسم مستوى المجموعة في القالب نفسه.
            bool groupBySection = templateName == "Furniture_mng.repx" && SectionFilterCheck.IsChecked == true;
            printReport = FurnitureInventoryReport.Create(templateName, reportRows, groupBySection);
            // ينشئ صفحات التقرير قبل عرضها داخل DocumentPreviewControl.
            printReport.CreateDocument();
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            ReleasePrint();
            UiMessages.Show(this, "تعذر إعداد تقرير الأثاث", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يفصل التقرير عن المعاينة عند إغلاقها حتى لا تبقى موارد مستند الطباعة محجوزة.
    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يحرر مستند DevExpress السابق قبل إنشاء معاينة أخرى أو إغلاق النافذة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    #region إغلاق النافذة والتنقل بلوحة المفاتيح
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (PrintFlyout.IsOpen) PrintFlyout.IsOpen = false;
        else Close();
        e.Handled = true;
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        closed = true;
        ++sectionLoadVersion;
        PrintFlyout.IsOpen = false;
        ReleasePrint();
    }
    #endregion
}
