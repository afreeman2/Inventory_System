using DevExpress.Xpf.Core;
using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using MahApps.Metro.Controls;
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.Data;
using System.Linq.Expressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MediaBrush = System.Windows.Media.Brush;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;
using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;

namespace Inventory_System.MainWindows;

public partial class BranchWorkStatisticsWindow : MetroWindow
{
    #region نماذج عرض إحصائيات الفروع
    // يمثل شريحة فرع في المخطط ويحفظ لون الفرع نفسه بجانب العدد والهندسة الدائرية.
    private sealed record BranchChartSlice(string BranchName, int Count, MediaBrush Color, Geometry Geometry);

    // يحمل بيانات بطاقة نوع المعاملة، بما فيها الشرائح ودليل ألوان الفروع.
    private sealed record BranchStatisticsChart(string Title, string Description, int Total,
        IReadOnlyList<BranchChartSlice> Slices, IReadOnlyList<BranchChartSlice> Legend);

    // يعرض أعداد الفواتير والعقود وكشوف الأثاث لفرع واحد في جدول الملخص.
    private sealed record BranchStatisticsRow(string BranchName, MediaBrush Color, MediaBrush RowBackground,
        int InvoiceCount, int ServiceCount, int InsuranceCount, int FurnitureCount)
    {
        public int TotalCount => InvoiceCount + ServiceCount + InsuranceCount + FurnitureCount;
    }

    private readonly CancellationTokenSource lifetime = new();
    private bool loaded;
    private bool busy;
    private bool closed;
    private int loadNumber;
    #endregion

    #region تهيئة النافذة والصلاحيات
    public BranchWorkStatisticsWindow()
    {
        InitializeComponent();
        Closed += (_, _) => { closed = true; lifetime.Cancel(); lifetime.Dispose(); };
    }

    // يمنع الدخول إلى الإحصائية دون صلاحية تقارير الفروع ويجهز سنوات الاختيار.
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (Inventory_System.Premises.PremisesSection.User?.branch_report != true || App.location?.Branch_ID != 21)
        {
            UiMessages.Show(this, "صلاحية إحصائيات الفروع", "لا تملك صلاحية عرض إحصائيات عمل الفروع.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        YearChoice.ItemsSource = Enumerable.Range(2000, DateTime.Today.Year - 1999).Reverse().ToArray();
        YearChoice.SelectedIndex = 0;
        loaded = true;
        _ = LoadStatisticsAsync();
    }
    #endregion

    #region تحميل إحصائيات الفروع للسنة المحددة
    // يعيد تحميل الأعداد عند تغيير السنة أو طلب التحديث، ويلغي عرض نتيجة طلب أقدم.
    private async Task LoadStatisticsAsync()
    {
        if (closed || busy || YearChoice.SelectedItem is not int year) return;
        if (Inventory_System.Premises.PremisesSection.User?.branch_report != true || App.location?.Branch_ID != 21)
        {
            Close();
            return;
        }

        busy = true;
        int requestNumber = ++loadNumber;
        RefreshButton.IsEnabled = false;
        YearChoice.IsEnabled = false;
        StatusText.Text = $"جارٍ تحميل إحصائيات الفروع لسنة {year}...";
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            // تشمل الإحصائية جميع الفروع، بما فيها الفروع التي لها معاملات تاريخية.
            var branches = await db.T_Branches.AsNoTracking()
                .OrderBy(branch => branch.Branch).ToListAsync(lifetime.Token);
            var branchIds = branches.Select(branch => branch.Branch_ID).ToArray();
            var from = new DateOnly(year, 1, 1);
            var to = new DateOnly(year + 1, 1, 1);

            // تجمع كل جداول الفواتير السكنية والهاتفية للمملوك والمؤجر تحت بند الفواتير.
            var invoiceCounts = new Dictionary<int, int>();
            Merge(invoiceCounts, await CountByBranchAsync(db.T_OwnedPremises_Waters.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(invoiceCounts, await CountByBranchAsync(db.T_RentalPremises_Waters.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(invoiceCounts, await CountByBranchAsync(db.T_OwnedPremises_Powers.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(invoiceCounts, await CountByBranchAsync(db.T_RentalPremises_Powers.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(invoiceCounts, await CountByBranchAsync(db.T_OwnedPremises_Phones.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(invoiceCounts, await CountByBranchAsync(db.T_RentalPremises_Phones.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));

            // يعتمد عدد عقود الخدمات والتأمين على تاريخ إدخال السجل السنوي.
            var serviceCounts = new Dictionary<int, int>();
            Merge(serviceCounts, await CountByBranchAsync(db.T_OwnedPremises_Serivecs.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(serviceCounts, await CountByBranchAsync(db.T_RentalPremises_Serivecs.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            var insuranceCounts = new Dictionary<int, int>();
            Merge(insuranceCounts, await CountByBranchAsync(db.T_OwnedPremises_Insucs.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));
            Merge(insuranceCounts, await CountByBranchAsync(db.T_RentalPremises_Insucs.AsNoTracking()
                .Where(row => branchIds.Contains(row.Branch_ID) && row.Date_Input >= from && row.Date_Input < to), row => row.Branch_ID, lifetime.Token));

            // يحصي كل كشف حصر أثاث وفق تاريخ مستنده، مع إدراج الفروع ذات العدد الصفري في الملخص.
            var furnitureCounts = await CountByBranchAsync(db.T_Furnitures.AsNoTracking()
                .Where(row => row.doc_date.HasValue && branchIds.Contains(row.Branch_ID)
                    && row.doc_date.Value >= from && row.doc_date.Value < to), row => row.Branch_ID, lifetime.Token);

            if (closed || requestNumber != loadNumber) return;
            var colors = branches.Select((branch, index) => (branch.Branch_ID, Brush: CreateBranchBrush(index)))
                .ToDictionary(pair => pair.Branch_ID, pair => pair.Brush);
            var rows = branches.Select((branch, index) => new BranchStatisticsRow(branch.Branch,
                colors[branch.Branch_ID], index % 2 == 0 ? WpfBrushes.White : new SolidColorBrush(WpfColor.FromRgb(246, 248, 252)),
                GetCount(invoiceCounts, branch.Branch_ID), GetCount(serviceCounts, branch.Branch_ID),
                GetCount(insuranceCounts, branch.Branch_ID), GetCount(furnitureCounts, branch.Branch_ID))).ToArray();

            ChartsList.ItemsSource = new[]
            {
                BuildChart("الفواتير المدخلة", "فواتير المياه والكهرباء والهاتف للمملوك والمؤجر", rows, row => row.InvoiceCount),
                BuildChart("عقود الخدمات", "العقود المسجلة لشركات الخدمات خلال السنة", rows, row => row.ServiceCount),
                BuildChart("عقود التأمين", "العقود المسجلة لشركات التأمين خلال السنة", rows, row => row.InsuranceCount),
                BuildChart("كشوف حصر الأثاث", "عدد كشوف الحصر المسجلة حسب تاريخ الكشف", rows, row => row.FurnitureCount)
            };
            SummaryRows.ItemsSource = rows;
            BranchesCountText.Text = $"{branches.Count:N0} فرع";
            StatusText.Text = branches.Count == 0
                ? "لا توجد فروع نشطة لعرضها."
                : $"أُنجز التحديث لسنة {year}. تُحتسب الفواتير من تاريخ الإدخال، وكشوف الأثاث من تاريخ الكشف.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل إحصائيات الفروع", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (!closed && requestNumber == loadNumber)
            {
                busy = false;
                RefreshButton.IsEnabled = true;
                YearChoice.IsEnabled = true;
            }
        }
    }

    // يجمع سجلات أي جدول حسب الفرع بعد تطبيق مدى التاريخ المحدد على الاستعلام.
    private static async Task<Dictionary<int, int>> CountByBranchAsync<T>(IQueryable<T> query,
        Expression<Func<T, int>> branchSelector, CancellationToken token) where T : class
    {
        var groups = await query.GroupBy(branchSelector)
            .Select(group => new { BranchId = group.Key, Count = group.Count() }).ToListAsync(token);
        return groups.ToDictionary(group => group.BranchId, group => group.Count);
    }

    // يضيف أعداد جدول إلى المجموع مع جمع الأنواع المتعددة للمعاملة نفسها.
    private static void Merge(Dictionary<int, int> target, Dictionary<int, int> source)
    {
        foreach (var pair in source) target[pair.Key] = target.GetValueOrDefault(pair.Key) + pair.Value;
    }

    // يعيد صفرًا للفروع التي لم تسجل معاملات من النوع المحدد في السنة.
    private static int GetCount(Dictionary<int, int> counts, int branchId) => counts.GetValueOrDefault(branchId);

    // يرسم شريحة دائرية مجوفة من لون الفرع كي تبقى الألوان موحدة في كل مخطط.
    private static BranchStatisticsChart BuildChart(string title, string description,
        IReadOnlyList<BranchStatisticsRow> rows, Func<BranchStatisticsRow, int> selector)
    {
        int total = rows.Sum(selector);
        var legend = rows.Select(row => new BranchChartSlice(row.BranchName, selector(row), row.Color,
            Geometry.Empty)).ToArray();
        var slices = new List<BranchChartSlice>();
        if (total > 0)
        {
            double startAngle = -90;
            foreach (var row in rows.Where(row => selector(row) > 0))
            {
                int count = selector(row);
                double sweep = count * 360d / total;
                slices.Add(new BranchChartSlice(row.BranchName, count, row.Color,
                    CreateDonutSlice(startAngle, sweep)));
                startAngle += sweep;
            }
        }
        return new BranchStatisticsChart(title, description, total, slices, legend);
    }

    // يوزع ألوانًا متباعدة وثابتة بحسب ترتيب الفروع لتسهيل المقارنة بين المخططات.
    private static MediaBrush CreateBranchBrush(int index)
    {
        double hue = (index * 137.508d + 212d) % 360d;
        const double saturation = 0.62;
        const double lightness = 0.43;
        double chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double x = chroma * (1 - Math.Abs(hue / 60d % 2 - 1));
        double m = lightness - chroma / 2;
        (double red, double green, double blue) components = hue switch
        {
            < 60 => (chroma, x, 0d), < 120 => (x, chroma, 0d), < 180 => (0d, chroma, x),
            < 240 => (0d, x, chroma), < 300 => (x, 0d, chroma), _ => (chroma, 0d, x)
        };
        var brush = new SolidColorBrush(WpfColor.FromRgb(ToByte(components.red + m), ToByte(components.green + m), ToByte(components.blue + m)));
        brush.Freeze();
        return brush;
    }

    // يحول مكون لون محسوب إلى قيمة بايت ضمن مدى RGB المسموح.
    private static byte ToByte(double component) => (byte)Math.Clamp((int)Math.Round(component * 255), 0, 255);

    // ينشئ مسار قطاع حلقي بإحداثيات موحدة تلائم طبقة الرسم المحددة في XAML.
    private static Geometry CreateDonutSlice(double startAngle, double sweepAngle)
    {
        const double center = 110;
        const double outerRadius = 108;
        const double innerRadius = 75;
        var geometry = new PathGeometry { FillRule = FillRule.EvenOdd };
        if (sweepAngle >= 359.999d)
        {
            AddCircle(geometry, center, outerRadius, clockwise: true);
            AddCircle(geometry, center, innerRadius, clockwise: false);
            return geometry;
        }

        WpfPoint outerStart = PointAt(center, outerRadius, startAngle);
        WpfPoint outerEnd = PointAt(center, outerRadius, startAngle + sweepAngle);
        WpfPoint innerEnd = PointAt(center, innerRadius, startAngle + sweepAngle);
        WpfPoint innerStart = PointAt(center, innerRadius, startAngle);
        var figure = new PathFigure { StartPoint = outerStart, IsClosed = true, IsFilled = true };
        figure.Segments.Add(new ArcSegment(outerEnd, new WpfSize(outerRadius, outerRadius), 0,
            sweepAngle > 180, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(innerEnd, true));
        figure.Segments.Add(new ArcSegment(innerStart, new WpfSize(innerRadius, innerRadius), 0,
            sweepAngle > 180, SweepDirection.Counterclockwise, true));
        geometry.Figures.Add(figure);
        return geometry;
    }

    // يضيف دائرة كاملة بمقطعين حتى تتكون حلقة حتى عند وجود فرع واحد فقط.
    private static void AddCircle(PathGeometry geometry, double center, double radius, bool clockwise)
    {
        var figure = new PathFigure { StartPoint = new WpfPoint(center, center - radius), IsClosed = true, IsFilled = true };
        var sweep = clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
        figure.Segments.Add(new ArcSegment(new WpfPoint(center, center + radius), new WpfSize(radius, radius), 0, false, sweep, true));
        figure.Segments.Add(new ArcSegment(new WpfPoint(center, center - radius), new WpfSize(radius, radius), 0, false, sweep, true));
        geometry.Figures.Add(figure);
    }

    // يحول زاوية الشريحة إلى نقطة على محيط الدائرة.
    private static WpfPoint PointAt(double center, double radius, double angleDegrees)
    {
        double angle = angleDegrees * Math.PI / 180d;
        return new WpfPoint(center + radius * Math.Cos(angle), center + radius * Math.Sin(angle));
    }
    #endregion

    #region أحداث اختيار السنة والإغلاق
    // يحدث الرسم عند تغيير السنة بعد اكتمال تهيئة الشاشة.
    private void YearChoice_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (loaded && !busy) _ = LoadStatisticsAsync();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = LoadStatisticsAsync();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // يدعم إغلاق الشاشة بزر Escape مع إلغاء أي تحميل ما زال جاريًا.
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
    #endregion
}
