using DevExpress.Xpf.Core;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using Inventory_System.Premises;
using Inventory_System.reports;
using MahApps.Metro.Controls;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Furniture;

public partial class BranchFurnitureReportsWindow : MetroWindow
{
    #region حالة الشاشة وصلاحية تقارير الفروع
    private readonly List<BranchFurnitureReportRow> reportRows = [];
    private XtraReport? printReport;
    private bool busy;
    private bool closed;

    private bool CanViewBranchFurniture => !closed && PremisesSection.User?.branch_report == true
        && App.location?.Branch_ID == 21;

    public BranchFurnitureReportsWindow()
    {
        InitializeComponent();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; PrintFlyout.IsOpen = false; ReleasePrint(); };
    }

    // يهيئ اتصال قاعدة البيانات من إعدادات المنظومة الحالية.
    private static Cont_maintContext CreateContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options
            ?? throw new InvalidOperationException("إعداد الاتصال بقاعدة البيانات غير جاهز."));
    }
    #endregion

    #region تحميل الفروع وتشغيل مرشحات التقرير
    // يعرض كل الفروع للمستخدم المخول من الفرع 21 ويجهز حقول البحث.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewBranchFurniture)
        {
            UiMessages.Show(this, "صلاحية تقارير حصر الأثاث للفروع",
                "تتاح تقارير الأثاث للفروع لمستخدمي الإدارة العامة في الفرع 21 ممن لديهم صلاحية تقارير الفروع.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        try
        {
            await using var db = CreateContext();
            BranchChoice.ItemsSource = await db.T_Branches.AsNoTracking()
                .OrderBy(branch => branch.Branch).ToListAsync();
            UpdateFilterState();
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل فروع التقرير", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يفعّل خانات الفرع والتاريخ مع الاحتفاظ بالقيم عند إيقاف المرشح.
    private void FilterChanged(object sender, RoutedEventArgs e) => UpdateFilterState();

    // يعيد التحقق من حقل الفرع فور اختيار عنصر من قائمته.
    private void BranchChoice_Changed(object sender, RoutedEventArgs e) => FieldFeedback.Clear(BranchChoice);

    private void UpdateFilterState()
    {
        if (BranchChoice is null || FromDate is null || ToDate is null) return;
        BranchChoice.IsEnabled = BranchFilterCheck.IsChecked == true;
        FromDate.IsEnabled = ToDate.IsEnabled = DateFilterCheck.IsChecked == true;
        FilterHint.Text = BranchFilterCheck.IsChecked == true
            ? "تظهر كشوف الفرع المحدد فقط."
            : "عند تعطيل مرشح الفرع تظهر سجلات جميع الفروع.";
    }

    // يجلب بنود كشوف الأثاث من كل المواقع الإدارية للفرع أو من جميع الفروع.
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanViewBranchFurniture) return;
        FieldFeedback.Clear(BranchChoice); FieldFeedback.Clear(FromDate); FieldFeedback.Clear(ToDate);
        int? branchId = null;
        if (BranchFilterCheck.IsChecked == true)
        {
            if (BranchChoice.SelectedItem is not T_Branch branch)
            {
                FieldFeedback.Reject(BranchChoice, "اختر الفرع المراد عرض تقريره.");
                StatusText.Text = "حدد الفرع أو أوقف مرشح الفرع لعرض كل الفروع.";
                return;
            }
            branchId = branch.Branch_ID;
        }

        DateOnly? from = DateFilterCheck.IsChecked == true && FromDate.EditValue is DateTime fromDate
            ? DateOnly.FromDateTime(fromDate) : null;
        DateOnly? to = DateFilterCheck.IsChecked == true && ToDate.EditValue is DateTime toDate
            ? DateOnly.FromDateTime(toDate) : null;
        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            FieldFeedback.Reject(FromDate, "تاريخ بداية التقرير يجب أن يسبق تاريخ النهاية.");
            StatusText.Text = "تحقق من ترتيب تاريخ البداية والنهاية.";
            return;
        }

        busy = true;
        SearchButton.IsEnabled = ClearButton.IsEnabled = PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ البحث في كشوف الأثاث...";
        try
        {
            await using var db = CreateContext();
            var query = from line in db.T_Furniture_Lists.AsNoTracking()
                        join branch in db.T_Branches.AsNoTracking() on line.Branch_ID equals branch.Branch_ID
                        select new { line, branch.Branch };
            if (branchId.HasValue) query = query.Where(row => row.line.Branch_ID == branchId.Value);
            if (from.HasValue) query = query.Where(row => row.line.T_Furniture.doc_date >= from.Value);
            if (to.HasValue) query = query.Where(row => row.line.T_Furniture.doc_date <= to.Value);

            var rows = await query.OrderByDescending(row => row.line.T_Furniture.doc_date)
                .ThenBy(row => row.Branch).ThenBy(row => row.line.T_Furniture.Build_ID)
                .ThenBy(row => row.line.Manag_ID).ThenBy(row => row.line.Secti_ID)
                .Select(row => new
                {
                    row.line.Furniture_ID,
                    row.line.T_Furniture.Build_ID,
                    row.line.Branch_ID,
                    row.Branch,
                    row.line.T_Furniture.doc_date,
                    Building = row.line.T_Furniture.T_Inventory_Location.In_Location,
                    row.line.T_Furniture.DataDesc,
                    Management = row.line.T_Manage.Manag,
                    Section = row.line.T_Section.Secti,
                    Type = row.line.T_Furniture_Type.Furniture_Type,
                    row.line.CountNo,
                    row.line.notes
                }).ToListAsync();

            if (closed) return;
            reportRows.Clear();
            var culture = CultureInfo.InvariantCulture;
            // يجمع كل البنود تحت رأس الكشف نفسه داخل الفرع، مع إبقاء معرّف الفرع ضمن مفتاح التجميع.
            reportRows.AddRange(rows.GroupBy(row => new
                {
                    row.Branch_ID, row.Furniture_ID, row.Build_ID, row.Branch, row.doc_date, row.Building, row.DataDesc
                })
                .OrderBy(group => group.Key.Branch, StringComparer.Ordinal)
                .ThenByDescending(group => group.Key.doc_date)
                .ThenByDescending(group => group.Key.Furniture_ID)
                .Select(group => new BranchFurnitureReportRow(group.Key.Furniture_ID, group.Key.Branch_ID,
                    group.Key.Branch,
                    group.Key.doc_date.HasValue ? $"\u200E{group.Key.doc_date.Value.ToString("dd-MM-yyyy", culture)}\u200E" : "",
                    group.Key.Building ?? "مقر غير متاح", group.Key.DataDesc ?? "", group.Count(),
                    group.Sum(row => row.CountNo), group.Select(row => new BranchFurnitureReportDetailRow(
                        row.Management, row.Section, row.Type, row.CountNo, row.notes ?? "")).ToArray())
                { BuildingId = group.Key.Build_ID }));
            ReportGrid.ItemsSource = reportRows.ToArray();
            RowsCountText.Text = reportRows.Sum(row => row.LineCount).ToString("N0", CultureInfo.CurrentCulture);
            BranchesCountText.Text = reportRows.Select(row => row.BranchName).Distinct(StringComparer.Ordinal)
                .Count().ToString("N0", CultureInfo.CurrentCulture);
            QuantityText.Text = reportRows.Sum(row => row.Quantity).ToString("N0", CultureInfo.CurrentCulture);
            PrintButton.IsEnabled = reportRows.Count > 0;
            StatusText.Text = reportRows.Count == 0 ? "لا توجد بنود حصر تطابق المعايير المحددة."
                : $"تم العثور على {reportRows.Count:N0} كشفًا يضم {RowsCountText.Text} بندًا في {BranchesCountText.Text} فرع.";
            // يفتح تفاصيل كل كشف عند ظهوره حتى تكون بنوده معروضة مباشرة أسفل الفرع.
            await Dispatcher.InvokeAsync(() =>
            {
                for (int index = 0; index < reportRows.Count; index++)
                {
                    if (reportRows[index].Details.Count == 0) continue;
                    int rowHandle = ReportGrid.GetRowHandleByListIndex(index);
                    if (rowHandle >= 0) ReportGrid.ExpandMasterRow(rowHandle);
                }
            }, DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تنفيذ تقرير أثاث الفروع", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            busy = false;
            if (!closed) SearchButton.IsEnabled = ClearButton.IsEnabled = true;
        }
    }

    // يفرغ معايير التقرير والنتائج السابقة دون المساس بقائمة الفروع.
    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        BranchChoice.SelectedIndex = -1;
        FromDate.EditValue = ToDate.EditValue = null;
        BranchFilterCheck.IsChecked = DateFilterCheck.IsChecked = false;
        UpdateFilterState();
        FieldFeedback.Clear(BranchChoice); FieldFeedback.Clear(FromDate); FieldFeedback.Clear(ToDate);
        reportRows.Clear();
        ReportGrid.ItemsSource = reportRows.ToArray();
        RowsCountText.Text = BranchesCountText.Text = QuantityText.Text = "—";
        PrintButton.IsEnabled = false;
        StatusText.Text = "تم مسح المعايير والنتائج.";
    }
    #endregion

    #region معاينة تقرير الأثاث والطباعة
    // ينشئ معاينة طباعة تتضمن الفرع وبيانات كل بند لتبقى السجلات قابلة للتمييز.
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (reportRows.Count == 0) return;
        try
        {
            ReleasePrint();
            printReport = BranchFurnitureInventoryReport.Create(reportRows);
            // ينشئ صفحات تقرير الفروع قبل ربط المصدر بعارض الطباعة.
            printReport.CreateDocument();
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            ReleasePrint();
            UiMessages.Show(this, "تعذر إعداد تقرير أثاث الفروع", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يحرر موارد التقرير عند إغلاق المعاينة أو الشاشة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    #region إغلاق الشاشة وإلغاء المعاينة
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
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
        PrintFlyout.IsOpen = false;
        ReleasePrint();
    }
    #endregion
}
