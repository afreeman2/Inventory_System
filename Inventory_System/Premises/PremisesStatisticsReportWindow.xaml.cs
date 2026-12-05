using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.Models;
using MahApps.Metro.Controls;
using System.Windows;
using System.Windows.Input;
using ReportBorderSide = DevExpress.XtraPrinting.BorderSide;
using ReportPaddingInfo = DevExpress.XtraPrinting.PaddingInfo;
using ReportRightToLeft = DevExpress.XtraReports.UI.RightToLeft;
using ReportTextAlignment = DevExpress.XtraPrinting.TextAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Premises;

public partial class PremisesStatisticsReportWindow : MetroWindow
{
    #region حالة الإحصائية
    private readonly PremisesData data;
    private readonly bool includeOwned;
    private readonly bool includeRented;
    private readonly CancellationTokenSource lifetime = new();
    private PremisesData.PremisesStatisticsReport? reportData;
    private XtraReport? printReport;
    private bool busy;
    private bool closed;

    internal PremisesStatisticsReportWindow(PremisesData premisesData, bool canViewOwned, bool canViewRented)
    {
        data = premisesData;
        includeOwned = canViewOwned;
        includeRented = canViewRented;
        InitializeComponent();
        StatisticsGrid.ItemsSource = Array.Empty<StatisticsLine>();
        Closed += (_, _) => { closed = true; lifetime.Cancel(); ReleasePrintReport(); lifetime.Dispose(); };
    }

    private bool CanViewStatistics => !closed && (includeOwned && data.CanViewReport(PremisesKind.Owned)
        || includeRented && data.CanViewReport(PremisesKind.Rented));
    #endregion

    #region تحميل خيارات المقرات
    // يتحقق من الصلاحية ثم يعرض المقرات المسموح بها للفترة والتقرير.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewStatistics)
        {
            UiMessages.Show(this, "إحصائية المقرات", "لا تملك صلاحية عرض إحصائية المقرات.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        FromDate.EditValue = new DateTime(DateTime.Today.Year, 1, 1);
        ToDate.EditValue = DateTime.Today;
        busy = true;
        try
        {
            var choices = new List<PremisesData.PremisesStatisticsChoice>();
            if (includeOwned && data.CanViewReport(PremisesKind.Owned))
                choices.AddRange((await data.LoadLocationsAsync(PremisesKind.Owned, lifetime.Token))
                    .Select(p => new PremisesData.PremisesStatisticsChoice(p.In_Location_ID, PremisesKind.Owned, p.In_Location)));
            if (includeRented && data.CanViewReport(PremisesKind.Rented))
                choices.AddRange((await data.LoadLocationsAsync(PremisesKind.Rented, lifetime.Token))
                    .Select(p => new PremisesData.PremisesStatisticsChoice(p.In_Location_ID, PremisesKind.Rented, p.In_Location)));
            BuildingChoice.ItemsSource = choices.OrderBy(p => p.Name).ThenBy(p => p.Kind).ToArray();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل المقرات", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يفعّل اختيار المقر فقط عند تحديد خيار الحصر لمقر واحد.
    private void BuildingFilterChanged(object sender, RoutedEventArgs e)
    {
        if (BuildingChoice is null) return;
        FieldFeedback.Clear(BuildingChoice);
        BuildingChoice.IsEnabled = SpecificBuildingCheck.IsChecked == true;
        if (!BuildingChoice.IsEnabled) BuildingChoice.SelectedItem = null;
    }
    #endregion

    #region حساب وعرض الإحصائية
    // يتحقق من الفترة ثم يعرض قيم المصروفات والديون المحسوبة لنطاق الصلاحية الحالي.
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanViewStatistics) return;
        FieldFeedback.Clear(FromDate);
        FieldFeedback.Clear(ToDate);
        FieldFeedback.Clear(BuildingChoice);
        if (FromDate.EditValue is not DateTime from)
        {
            FieldFeedback.Reject(FromDate, "حدد تاريخ بداية الفترة.");
            return;
        }
        if (ToDate.EditValue is not DateTime to)
        {
            FieldFeedback.Reject(ToDate, "حدد تاريخ نهاية الفترة.");
            return;
        }
        if (from.Date > to.Date)
        {
            FieldFeedback.Reject(ToDate, "تاريخ النهاية يجب أن يكون بعد تاريخ البداية أو مساويًا له.");
            return;
        }
        if (SpecificBuildingCheck.IsChecked == true && BuildingChoice.SelectedItem is not PremisesData.PremisesStatisticsChoice)
        {
            FieldFeedback.Reject(BuildingChoice, "اختر المقر الذي تريد حصر بياناته.");
            return;
        }

        busy = true;
        SearchButton.IsEnabled = PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ حساب الإحصائية…";
        try
        {
            var selected = SpecificBuildingCheck.IsChecked == true
                ? BuildingChoice.SelectedItem as PremisesData.PremisesStatisticsChoice
                : null;
            reportData = await data.LoadPremisesStatisticsAsync(DateOnly.FromDateTime(from), DateOnly.FromDateTime(to),
                selected, includeOwned && data.CanViewReport(PremisesKind.Owned),
                includeRented && data.CanViewReport(PremisesKind.Rented), lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            StatisticsGrid.ItemsSource = BuildLines(reportData);
            TotalExpensesAmount.Text = PremisesData.FormatStatisticsAmount(reportData.Total.Expenses);
            TotalDebtsAmount.Text = PremisesData.FormatStatisticsAmount(reportData.Total.Debts);
            PrintButton.IsEnabled = true;
            StatusText.Text = $"الفترة من {from:dd-MM-yyyy} إلى {to:dd-MM-yyyy} — {reportData.BuildingCaption}.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            reportData = null;
            StatisticsGrid.ItemsSource = Array.Empty<StatisticsLine>();
            TotalExpensesAmount.Text = TotalDebtsAmount.Text = "—";
            if (!closed) UiMessages.Show(this, "تعذر حساب الإحصائية", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "تعذّر تحميل الإحصائية.";
        }
        finally
        {
            busy = false;
            if (!closed) SearchButton.IsEnabled = true;
        }
    }

    // ينشئ صفوف البيانات ويكرر قيم الإجماليين في حقول مخفية يحسبها تذييل الداتا قرد.
    private static IReadOnlyList<StatisticsLine> BuildLines(PremisesData.PremisesStatisticsReport report)
    {
        var owned = report.Owned;
        var rented = report.Rented;
        var lines = new List<StatisticsLine>
        {
            Line("فواتير المياه", owned.Water, rented.Water),
            Line("فواتير الكهرباء", owned.Power, rented.Power),
            Line("فواتير الهاتف", owned.Phone, rented.Phone),
            Line("عقود التأمين", owned.Insurance, rented.Insurance),
            Line("عقود شركات الخدمات", owned.Services, rented.Services),
            Line("ديون عدادات المياه", owned.WaterDebt, rented.WaterDebt),
            Line("ديون عدادات الكهرباء", owned.PowerDebt, rented.PowerDebt),
            Line("ديون خطوط الهاتف", owned.PhoneDebt, rented.PhoneDebt)
        };
        return lines.Select(line => line with
        {
            ExpensesSummaryValue = report.Total.Expenses,
            DebtsSummaryValue = report.Total.Debts
        }).ToArray();
    }

    private static StatisticsLine Line(string caption, decimal owned, decimal rented) =>
        new(caption, owned, rented, owned + rented);

    // ينسق المبالغ في صورة موحدة للجدول ومعاينة التقرير.
    private sealed record StatisticsLine(string Category, decimal Owned, decimal Rented, decimal Total)
    {
        // يحمل قيم الملخص الثابت حتى لا تتأثر بجمع أنواع المصروفات والديون معًا.
        public decimal ExpensesSummaryValue { get; init; }
        public decimal DebtsSummaryValue { get; init; }
        public string OwnedText => PremisesData.FormatStatisticsAmount(Owned);
        public string RentedText => PremisesData.FormatStatisticsAmount(Rented);
        public string TotalText => PremisesData.FormatStatisticsAmount(Total);
    }
    #endregion

    #region طباعة الإحصائية
    // ينشئ المعاينة في عارض التقارير المشترك ويحرر المستند عند إغلاق اللوحة.
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (reportData is null || !CanViewStatistics) return;
        ReleasePrintReport();
        XtraReport? report = null;
        try
        {
            report = CreatePrintReport(reportData);
            report.CreateDocument();
            printReport = report;
            report = null;
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            report?.Dispose();
            ReleasePrintReport();
            UiMessages.Show(this, "تعذر إعداد إحصائية المقرات", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يبني معاينة منسقة بهوية المنظومة ويستخدم القيم نفسها لمنع اختلاف المجاميع.
    private static XtraReport CreatePrintReport(PremisesData.PremisesStatisticsReport report)
    {
        var document = new XtraReport
        {
            DisplayName = "إحصائية المقرات الشاملة",
            Landscape = false,
            PaperKind = DevExpress.Drawing.Printing.DXPaperKind.A4,
            Margins = new System.Drawing.Printing.Margins(32, 32, 32, 32),
            RightToLeft = ReportRightToLeft.Yes,
            RightToLeftLayout = RightToLeftLayout.Yes,
            Font = new System.Drawing.Font("Arial", 10.5f)
        };
        const float tableWidth = 760f;
        var header = new ReportHeaderBand { HeightF = 184 };
        document.Bands.Add(header);
        header.Controls.Add(MakeLabel(report.BranchName, 0, 12, 285, 32, 15f, true, System.Drawing.Color.FromArgb(23, 39, 71)));
        header.Controls.Add(MakeLabel("صندوق الضمان الاجتماعي", 475, 12, 285, 32, 15f, true, System.Drawing.Color.FromArgb(23, 39, 71)));
        header.Controls.Add(MakeLabel(report.UnitName, 0, 76, 285, 28, 12f, false, System.Drawing.Color.FromArgb(104, 113, 136)));
        header.Controls.Add(MakeLabel(report.DepartmentName, 475, 76, 285, 28, 12f, false, System.Drawing.Color.FromArgb(104, 113, 136)));

        // يضع شعار المؤسسة في وسط الترويسة المتوافقة مع قوالب التقارير الحالية.
        using (var logoStream = new System.IO.MemoryStream(Properties.Resources.SsfLogo_transparent))
        using (var sourceImage = System.Drawing.Image.FromStream(logoStream))
        {
            var logo = new System.Drawing.Bitmap(sourceImage);
            header.Controls.Add(new XRPictureBox
            {
                Image = logo,
                Sizing = DevExpress.XtraPrinting.ImageSizeMode.ZoomImage,
                LocationF = new System.Drawing.PointF(350, 5),
                SizeF = new System.Drawing.SizeF(60, 66)
            });
        }

        var titleCard = new XRPanel
        {
            LocationF = new System.Drawing.PointF(0, 108), SizeF = new System.Drawing.SizeF(tableWidth, 62),
            BackColor = System.Drawing.Color.FromArgb(237, 241, 250),
            BorderColor = System.Drawing.Color.FromArgb(221, 226, 237), BorderWidth = 1,
            Borders = ReportBorderSide.All
        };
        titleCard.Controls.Add(MakeLabel($"إحصائية المقرات — {report.BuildingCaption}", 10, 4, tableWidth - 20, 29, 16f, true,
            System.Drawing.Color.FromArgb(23, 39, 71)));
        titleCard.Controls.Add(MakeLabel($"الفترة من {report.From:dd/MM/yyyy} إلى {report.To:dd/MM/yyyy}", 10, 32, tableWidth - 20, 22, 11f, false,
            System.Drawing.Color.FromArgb(104, 113, 136)));
        header.Controls.Add(titleCard);

        var titles = new[] { "الفئة", "البيان", "المقرات المملوكة", "المقرات المؤجرة", "الإجمالي" };
        var widths = new[] { 130f, 190f, 146f, 146f, 148f };
        var titleTable = MakeTable(titles, widths, header: true);
        titleTable.LocationF = new System.Drawing.PointF(0, 0);
        var group = new GroupHeaderBand { HeightF = 40, RepeatEveryPage = true };
        group.Controls.Add(titleTable);
        document.Bands.Add(group);

        var owned = report.Owned;
        var rented = report.Rented;
        var rows = new[]
        {
            PrintLine.For("حصر عدادات المياه", "قيمة سداد عدادات المياه", owned.Water, rented.Water),
            PrintLine.For("حصر عدادات المياه", "ديون عدادات المياه", owned.WaterDebt, rented.WaterDebt),
            PrintLine.For("حصر عدادات الكهرباء", "قيمة سداد عدادات الكهرباء", owned.Power, rented.Power),
            PrintLine.For("حصر عدادات الكهرباء", "ديون عدادات الكهرباء", owned.PowerDebt, rented.PowerDebt),
            PrintLine.For("حصر عدادات خطوط الهاتف", "قيمة سداد خطوط الهاتف", owned.Phone, rented.Phone),
            PrintLine.For("حصر عدادات خطوط الهاتف", "ديون خطوط الهاتف", owned.PhoneDebt, rented.PhoneDebt),
            PrintLine.For("حصر عقود التأمين", "قيمة إجراءات التأمين", owned.Insurance, rented.Insurance),
            PrintLine.For("حصر عقود الخدمات", "قيمة عقود الخدمات", owned.Services, rented.Services)
        };
        document.DataSource = rows;
        var detail = new DetailBand { HeightF = 42, KeepTogether = true };
        var bodyTable = new XRTable { WidthF = widths.Sum(), HeightF = 40, Borders = ReportBorderSide.All,
            BorderColor = System.Drawing.Color.FromArgb(221, 226, 237), BorderWidth = 1, RightToLeft = ReportRightToLeft.Yes };
        var row = new XRTableRow();
        foreach (var (field, width) in new[] { ("Group", widths[0]), ("Caption", widths[1]),
                     ("OwnedText", widths[2]), ("RentedText", widths[3]), ("TotalText", widths[4]) })
        {
            bool categoryCell = field == "Group";
            var cell = new XRTableCell { WidthF = width, TextAlignment = ReportTextAlignment.MiddleCenter,
                Padding = new ReportPaddingInfo(5, 5, 4, 4),
                ForeColor = categoryCell ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(45, 51, 71),
                Font = new System.Drawing.Font("Arial", categoryCell ? 9.5f : 10f,
                    categoryCell ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular),
                Borders = ReportBorderSide.All, BorderColor = System.Drawing.Color.FromArgb(221, 226, 237), BorderWidth = 1,
                BackColor = categoryCell ? System.Drawing.Color.FromArgb(33, 63, 106)
                    : field == "Caption" ? System.Drawing.Color.FromArgb(247, 248, 251) : System.Drawing.Color.White,
                Multiline = true, CanGrow = true };
            cell.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", "Text", $"[{field}]"));
            row.Cells.Add(cell);
        }
        bodyTable.Rows.Add(row);
        detail.Controls.Add(bodyTable);
        document.Bands.Add(detail);

        // يعرض مجموع السداد والديون المحسوبين عشريًا بدل صيغ الملخص التي كانت تظهر #Error.
        var footer = new ReportFooterBand { HeightF = 72 };
        var expenseCard = new XRPanel { LocationF = new System.Drawing.PointF(0, 10), SizeF = new System.Drawing.SizeF(370, 52),
            BackColor = System.Drawing.Color.FromArgb(237, 241, 250), BorderColor = System.Drawing.Color.FromArgb(221, 226, 237),
            Borders = ReportBorderSide.All, BorderWidth = 1 };
        expenseCard.Controls.Add(MakeLabel($"إجمالي المصروفات    {PremisesData.FormatStatisticsAmount(report.Total.Expenses)}", 8, 4, 354, 42, 12f, true,
            System.Drawing.Color.FromArgb(23, 39, 71)));
        var debtCard = new XRPanel { LocationF = new System.Drawing.PointF(390, 10), SizeF = new System.Drawing.SizeF(370, 52),
            BackColor = System.Drawing.Color.FromArgb(251, 246, 234), BorderColor = System.Drawing.Color.FromArgb(233, 221, 190),
            Borders = ReportBorderSide.All, BorderWidth = 1 };
        debtCard.Controls.Add(MakeLabel($"إجمالي الديون    {PremisesData.FormatStatisticsAmount(report.Total.Debts)}", 8, 4, 354, 42, 12f, true,
            System.Drawing.Color.FromArgb(116, 85, 30)));
        footer.Controls.Add(expenseCard);
        footer.Controls.Add(debtCard);

        // يضع مسميات التوقيعين في تذييل الصفحة الثابت ليبقيا عند أسفل الورقة.
        var signatureFooter = new PageFooterBand { HeightF = 70 };
        var departmentSignature = MakeLabel(report.DepartmentHead, 0, 0, 350, 26, 11.5f, true,
            System.Drawing.Color.FromArgb(45, 51, 71));
        var unitSignature = MakeLabel(report.UnitHead, 410, 0, 350, 26, 11.5f, true,
            System.Drawing.Color.FromArgb(45, 51, 71));
        var departmentLine = new XRLine { LocationF = new System.Drawing.PointF(55, 38), SizeF = new System.Drawing.SizeF(240, 0),
            LineWidth = 1, ForeColor = System.Drawing.Color.FromArgb(104, 113, 136) };
        var unitLine = new XRLine { LocationF = new System.Drawing.PointF(465, 38), SizeF = new System.Drawing.SizeF(240, 0),
            LineWidth = 1, ForeColor = System.Drawing.Color.FromArgb(104, 113, 136) };
        foreach (XRControl signatureControl in new XRControl[] { departmentSignature, unitSignature, departmentLine, unitLine })
            ShowOnLastPageOnly(signatureControl);
        signatureFooter.Controls.Add(departmentSignature);
        signatureFooter.Controls.Add(unitSignature);
        signatureFooter.Controls.Add(departmentLine);
        signatureFooter.Controls.Add(unitLine);
        document.Bands.Add(footer);
        document.Bands.Add(signatureFooter);
        return document;
    }

    // يبقي التوقيع في نهاية المستند من دون تكراره أسفل الصفحات السابقة.
    private static void ShowOnLastPageOnly(XRControl control) => control.PrintOnPage += (_, args) =>
    {
        if (args.PageCount > 0 && args.PageIndex != args.PageCount - 1) args.Cancel = true;
    };

    // يجمع نص الفئة والبيان والقيم في نموذج الطباعة من نفس المصدر الحسابي.
    private sealed record PrintLine(string Group, string Caption, decimal Owned, decimal Rented, decimal Total)
    {
        public string OwnedText => PremisesData.FormatStatisticsAmount(Owned);
        public string RentedText => PremisesData.FormatStatisticsAmount(Rented);
        public string TotalText => PremisesData.FormatStatisticsAmount(Total);

        public static PrintLine For(string group, string caption, decimal owned, decimal rented) =>
            new(group, caption, owned, rented, owned + rented);
    }

    private static XRLabel MakeLabel(string text, float x, float y, float width, float height, float size, bool bold,
        System.Drawing.Color? foreground = null) =>
        new() { Text = text, LocationF = new System.Drawing.PointF(x, y), SizeF = new System.Drawing.SizeF(width, height),
            Font = new System.Drawing.Font("Arial", size, bold ? System.Drawing.FontStyle.Bold : System.Drawing.FontStyle.Regular),
            TextAlignment = ReportTextAlignment.MiddleCenter, ForeColor = foreground ?? System.Drawing.Color.FromArgb(37, 58, 98) };

    private static XRTable MakeTable(string[] captions, float[] widths, bool header)
    {
        var table = new XRTable { WidthF = widths.Sum(), HeightF = 40,
            Borders = ReportBorderSide.All, BorderColor = System.Drawing.Color.FromArgb(221, 226, 237), BorderWidth = 1,
            RightToLeft = ReportRightToLeft.Yes };
        var row = new XRTableRow();
        for (int i = 0; i < captions.Length; i++)
            row.Cells.Add(new XRTableCell { Text = captions[i], WidthF = widths[i],
                BackColor = header ? System.Drawing.Color.FromArgb(23, 39, 71) : System.Drawing.Color.White,
                ForeColor = header ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(45, 51, 71),
                Font = new System.Drawing.Font("Arial", header ? 10f : 11f, System.Drawing.FontStyle.Bold),
                TextAlignment = ReportTextAlignment.MiddleCenter, Padding = new ReportPaddingInfo(4, 4, 3, 3),
                Borders = ReportBorderSide.All, BorderColor = System.Drawing.Color.FromArgb(69, 98, 141), BorderWidth = 1 });
        table.Rows.Add(row);
        return table;
    }

    private void ReleasePrintReport()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }

    // يفصل المستند عن العارض عند إغلاق لوحة الطباعة لتحرير موارده.
    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrintReport();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;
    #endregion

    #region إغلاق الشاشة
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        closed = true;
        lifetime.Cancel();
        PrintFlyout.IsOpen = false;
        ReleasePrintReport();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (PrintFlyout.IsOpen) PrintFlyout.IsOpen = false;
        else Close();
        e.Handled = true;
    }
    #endregion
}

