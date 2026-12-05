using Inventory_System.Dashboard;
using Inventory_System.Premises;
using MahApps.Metro.Controls;
using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.MainWindows;

public partial class BranchReportsWindow : MetroWindow
{
    #region حالة اختيار تقارير الفروع
    private sealed record ReportCard(PremisesSection Section, bool IsEnabled, string Description)
    {
        public string Title => Section.Title;
        public MahApps.Metro.IconPacks.PackIconMaterialKind Icon => Section.Icon;
    }

    private readonly PremisesKind selectedKind;
    private bool closed;
    #endregion

    #region تحميل الفروع وعرض أقسام التقارير
    internal BranchReportsWindow(PremisesKind kind)
    {
        selectedKind = kind;
        InitializeComponent();
        Closed += (_, _) => closed = true;
    }

    // يتحقق من صلاحية الفرع ويعرض بطاقات نوع العقارات المختار.
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (PremisesSection.User?.branch_report != true || App.location?.Branch_ID != 21)
        {
            UiMessages.Show(this, "صلاحية تقارير الفروع", "لا تملك صلاحية عرض تقارير الفروع.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        RefreshReportCards();
    }

    // يحصر البطاقات في أقسام التقرير الخاص بنوع العقار الذي اختير من القائمة السابقة.
    private void RefreshReportCards()
    {
        if (ReportChoices is null) return;
        string kindName = selectedKind == PremisesKind.Rented ? "المؤجرة" : "المملوكة";
        WindowTitle.Text = $"تقارير حصر العقارات {kindName} للفروع";
        bool canReport = PremisesSection.CanReport(selectedKind) || PremisesSection.User?.branch_report == true;
        ReportChoices.ItemsSource = PremisesSection.All
            .Where(section => section.Register is not (PremisesRegister.Archive
                or PremisesRegister.Locations or PremisesRegister.PhoneNumbers))
            .Select(section => new ReportCard(section, canReport,
                $"استعراض تقارير {section.Title} للمقرات {kindName} حسب الفرع."))
            .ToArray();
        StatusText.Text = canReport
            ? "اختر التقرير، ثم فعّل «حسب الفرع» من معايير شاشة التقرير لتحديد الفرع."
            : "لا تملك صلاحية تقارير هذا النوع من الحصر.";
    }

    #endregion

    #region فتح واجهة التقرير المختارة بنطاق الفرع
    // يفتح شاشة التقرير التفصيلية نفسها باستخدام مصدر بيانات مخصص لنطاق الفرع المختار.
    private void ReportCard_Click(object sender, RoutedEventArgs e)
    {
        if (closed || PremisesSection.User?.branch_report != true || App.location?.Branch_ID != 21
            || sender is not FrameworkElement { DataContext: ReportCard card } || !card.IsEnabled) return;

        // يبدأ التقرير بجميع الفروع؛ اختيار فرع بعينه يتم من داخل شاشة التقرير نفسها.
        var reportData = new PremisesData(PremisesData.CreateContext, allBranchScope: true);

        Window report = card.Section.Register switch
        {
            PremisesRegister.Contracts => new OwnedContractsReportWindow(reportData, selectedKind),
            PremisesRegister.Water => new OwnedWaterReportWindow(reportData, selectedKind),
            PremisesRegister.Power => new OwnedPowerReportWindow(reportData, selectedKind),
            PremisesRegister.PhoneBills => new OwnedPhoneReportWindow(reportData, selectedKind),
            PremisesRegister.Insurance => new OwnedInsuranceReportWindow(reportData, selectedKind),
            PremisesRegister.Services => new OwnedServiceReportWindow(reportData, selectedKind),
            _ => throw new InvalidOperationException("نوع التقرير المحدد غير متاح.")
        };
        report.Owner = this;
        report.ShowDialog();
    }
    #endregion

    #region إغلاق النافذة والتنقل
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
    #endregion
}
