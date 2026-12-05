using DevExpress.Data.Filtering;
using DevExpress.Xpf.Editors.Helpers;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.Models;
using Inventory_System.reports;
using MahApps.Metro.Controls;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Premises;

public partial class OwnedContractsReportWindow : MetroWindow
{
    #region حالة التقرير والتحميل
    private PremisesData data;
    private readonly PremisesKind kind;
    private readonly CancellationTokenSource lifetime = new();
    private List<PremisesData.OwnedContractReportRow> rows = [];
    private List<PremisesData.OwnedContractBuildingGroup> buildingGroups = [];
    private XtraReport? printReport;
    private bool busy;
    private bool scopeLoading;
    private bool branchScopeAvailable = true;
    private bool closed;

    internal OwnedContractsReportWindow(PremisesData premisesData, PremisesKind kind = PremisesKind.Owned)
    {
        data = premisesData;
        this.kind = kind;
        InitializeComponent();
        // يضبط اسم الشاشة حسب نوع المقر مع الحفاظ على قالب التقرير نفسه.
        Title = Title.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        ReportHeading.Text = ReportHeading.Text.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        // نهيئ مصدرًا فارغًا فور إنشاء الجدول، فلا يصل قارئ الواجهة إلى رؤوس بلا مصدر بيانات أثناء تحميل القوائم.
        ContractsGrid.ItemsSource = buildingGroups;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; lifetime.Cancel(); ReleasePrint(); lifetime.Dispose(); };
    }

    private string BuildingLabel => kind == PremisesKind.Rented ? "المؤجرة" : "المملوكة";
    private bool CanViewReports => !closed && data.CanViewReport(kind);
    #endregion

    #region تحميل المرشحات والبحث العربي
    // يتحقق من صلاحية التقرير ثم يحمّل قوائم المقرات والمستفيدين من موقع الدخول.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewReports)
        {
            UiMessages.Show(this, "تقارير العقود", "لا تملك صلاحية عرض تقارير هذا النوع من المقرات.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        busy = true;
        try
        {
            var token = lifetime.Token;
            // يقتصر مرشح الفرع وقائمة الفروع على واجهات تقارير الفروع فقط.
            bool showBranchFilter = data.IsBranchReportScope && PremisesData.CanAccessBranchReports;
            BranchFilterPanel.Visibility = showBranchFilter ? Visibility.Visible : Visibility.Collapsed;
            BranchChoice.ItemsSource = showBranchFilter ? await data.LoadBranchesAsync(token) : Array.Empty<T_Branch>();
            PremiseChoice.ItemsSource = await data.LoadLocationsAsync(kind, token);
            BeneficiaryChoice.ItemsSource = await data.LoadOwnedContractBeneficiariesAsync(token);
            PrintModeChoice.ItemsSource = new[] { "طباعة الكشف الحالي", "طباعة بحسب التاريخ", "طباعة بحسب المستفيد" };
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل معايير التقرير", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يطابق البحث أثناء الكتابة ببداية الاسم بعد توحيد أشكال الحروف العربية.
    private void ArabicLookup_SubstituteDisplayFilter(object sender, SubstituteDisplayFilterEventArgs e)
    {
        string normalized = ArabicGridSearch.Normalize(e.DisplayText);
        if (normalized.Length == 0) return;
        e.DisplayFilter = new FunctionOperator(FunctionOperatorType.StartsWith,
            new OperandProperty(sender == PremiseChoice ? nameof(T_Inventory_Location.In_Location) : nameof(T_Benef.Benef)),
            new OperandValue(normalized));
        e.Handled = true;
    }

    // يحدّث نطاق التقرير وقائمة المباني فور تغيير مرشح الفرع داخل شاشة التقرير.
    private async void BranchFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!PremisesData.CanAccessBranchReports || BranchChoice is null) return;
        BranchChoice.IsEnabled = BranchFilterCheck.IsChecked == true;
        if (IsLoaded) await RefreshBranchScopeAsync();
    }

    // يحمّل المباني التابعة للفرع المختار ويعيد ضبط المبنى السابق عند تبديل الفرع.
    private async void BranchChoice_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (PremisesData.CanAccessBranchReports && IsLoaded && BranchFilterCheck.IsChecked == true) await RefreshBranchScopeAsync();
    }

    // يبدل مصدر البيانات بين جميع الفروع والفرع المحدد ويحافظ على معايير التقرير الأخرى.
    private async Task RefreshBranchScopeAsync()
    {
        if (!PremisesData.CanAccessBranchReports || scopeLoading || busy || closed) return;
        branchScopeAvailable = true;
        scopeLoading = true;
        SearchButton.IsEnabled = false;
        rows = [];
        buildingGroups = [];
        ContractsGrid.ItemsSource = buildingGroups;
        PrintButton.IsEnabled = false;
        try
        {
            if (BranchFilterCheck.IsChecked != true) BranchChoice.SelectedItem = null;
            int? branchId = BranchFilterCheck.IsChecked == true
                ? (BranchChoice.SelectedItem as T_Branch)?.Branch_ID : null;
            var scopedData = await PremisesData.CreateBranchReportScopeAsync(branchId, lifetime.Token);
            if (scopedData is null)
            {
                branchScopeAvailable = false;
                BranchChoice.Focus();
                StatusText.Text = "الفرع المختار لا يحتوي على موقع إداري لعرض تقاريره.";
            }
            else
            {
                data = scopedData;
                StatusText.Text = branchId is null
                    ? "سيعرض التقرير بيانات جميع الفروع مع تجميع الفرع أولًا."
                    : "تم تحديد نطاق التقرير بفرع واحد وجميع مواقعه الإدارية.";
            }
            PremiseChoice.SelectedItem = null;
            PremiseChoice.ItemsSource = await data.LoadLocationsAsync(kind, lifetime.Token);
            BeneficiaryChoice.SelectedItem = null;
            BeneficiaryChoice.ItemsSource = await data.LoadOwnedContractBeneficiariesAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            branchScopeAvailable = false;
            if (!closed) UiMessages.Show(this, "تعذّر تغيير نطاق الفرع", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            scopeLoading = false;
            if (!closed) SearchButton.IsEnabled = true;
        }
    }
    // يفعّل خانات المبنى والتاريخ ومرشحات التقرير الإضافية وفق مربعاتها.
    private void FilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (PremiseChoice is null || FromDate is null) return;
        PremiseChoice.IsEnabled = BuildingFilterCheck.IsChecked == true;
        FromDate.IsEnabled = ToDate.IsEnabled = DateFilterCheck.IsChecked == true;
        BeneficiaryChoice.IsEnabled = BeneficiaryFilterCheck.IsChecked == true;
    }

    // يتحقق من المرشحات ثم يحمّل العقود المطابقة من قاعدة البيانات.
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (busy || scopeLoading || !CanViewReports) return;
        if (BranchFilterCheck.IsChecked == true && !PremisesData.CanAccessBranchReports) return;
        FieldFeedback.Clear(PremiseChoice);
        FieldFeedback.Clear(BranchChoice);
        if (BranchFilterCheck.IsChecked == true && BranchChoice.SelectedItem is not T_Branch)
        {
            StatusText.Text = "اختر الفرع قبل عرض التقرير.";
            FieldFeedback.Reject(BranchChoice, "اختر الفرع المطلوب.");
            return;
        }
        if (BranchFilterCheck.IsChecked == true && !branchScopeAvailable)
        {
            StatusText.Text = "لا يوجد موقع إداري لهذا الفرع لعرض تقاريره.";
            return;
        }
        FieldFeedback.Clear(FromDate);
        FieldFeedback.Clear(ToDate);
        FieldFeedback.Clear(BeneficiaryChoice);
        FieldFeedback.Clear(PremiseChoice);
        // لا يضيّق المباني إلا عند تفعيل مربعه، وعندها يجب اختيار مبنى محدد.
        T_Inventory_Location? premise = null;
        if (BuildingFilterCheck.IsChecked == true)
        {
            if (PremiseChoice.SelectedItem is not T_Inventory_Location selectedPremise)
            {
                StatusText.Text = "اختر المبنى لتفعيل التصفية به.";
                FieldFeedback.Reject(PremiseChoice, "اختر المبنى المطلوب لعرض عقوده فقط.");
                return;
            }
            premise = selectedPremise;
        }

        DateOnly? from = null;
        DateOnly? to = null;
        if (DateFilterCheck.IsChecked == true)
        {
            if (FromDate.EditValue is not DateTime fromValue || ToDate.EditValue is not DateTime toValue)
            {
                StatusText.Text = "أدخل تاريخ البداية والنهاية لتفعيل البحث الزمني.";
                if (FromDate.EditValue is not DateTime) FieldFeedback.Reject(FromDate, "أدخل تاريخ البداية.");
                else FieldFeedback.Reject(ToDate, "أدخل تاريخ النهاية.");
                return;
            }
            from = DateOnly.FromDateTime(fromValue);
            to = DateOnly.FromDateTime(toValue);
            if (from > to)
            {
                StatusText.Text = "تاريخ البداية يجب ألا يتجاوز تاريخ النهاية.";
                FieldFeedback.Reject(ToDate, "يجب أن يكون تاريخ النهاية مساويًا للبداية أو بعدها.");
                return;
            }
        }

        T_Benef? selectedBeneficiary = null;
        if (BeneficiaryFilterCheck.IsChecked == true)
        {
            if (BeneficiaryChoice.SelectedItem is not T_Benef beneficiary)
            {
                StatusText.Text = "اختر المستفيد لتفعيل البحث به.";
                FieldFeedback.Reject(BeneficiaryChoice, "اختر المستفيد.");
                return;
            }
            selectedBeneficiary = beneficiary;
        }

        busy = true;
        SearchButton.IsEnabled = PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ تحميل عقود المباني…";
        try
        {
            var token = lifetime.Token;
            rows = await data.SearchOwnedContractsAsync(kind, premise, from, to, selectedBeneficiary, token);
            if (closed || token.IsCancellationRequested) return;
            if (PrintModeChoice.SelectedIndex == 2)
                rows = rows.OrderBy(item => item.Beneficiary, StringComparer.CurrentCulture).ThenByDescending(item => item.Date).ToList();
            // ينشئ صفًا رئيسيًا لكل مبنى ويضع عقوده في جدول التفاصيل ذي الرؤوس المستقلة.
            buildingGroups = rows.GroupBy(item => new { item.BranchId, item.BuildingId })
                .Select(group => new PremisesData.OwnedContractBuildingGroup(group.Key.BuildingId,
                    group.First().Premise, group.ToList()) { BranchName = PremisesData.GetBranchName(group.Key.BranchId) })
                .OrderBy(group => group.Name, StringComparer.CurrentCulture)
                .ToList();
            ContractsGrid.ItemsSource = buildingGroups;
            ExpandBuildingDetails();
            PrintButton.IsEnabled = rows.Count > 0;
            int buildingCount = buildingGroups.Count;
            StatusText.Text = rows.Count == 0 ? "لا توجد عقود مطابقة للمعايير."
                : $"عدد المباني: {buildingCount:N0}  •  عدد العقود: {rows.Count:N0}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تنفيذ تقرير العقود", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            busy = false;
            if (!closed)
            {
                SearchButton.IsEnabled = true;
                PrintButton.IsEnabled = rows.Count > 0;
            }
        }
    }

    // يفتح تفاصيل كل مبنى بعد أن ينشئ الجدول صفوفه، لتظهر عقوده ورؤوسها تحته مباشرة.
    private void ExpandBuildingDetails()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (closed) return;
            for (int visibleIndex = 0; visibleIndex < buildingGroups.Count; visibleIndex++)
            {
                int rowHandle = ContractsGrid.GetRowHandleByVisibleIndex(visibleIndex);
                if (rowHandle >= 0) ContractsGrid.ExpandMasterRow(rowHandle);
            }
        }));
    }
    #endregion

    #region الطباعة ومعاينة تقرير العقود
    // ينشئ تقريرًا من النتائج الحالية وفق ترتيب الطباعة الذي اختاره المستخدم.
    private void Print_Click(object sender, RoutedEventArgs e)
    {
        FieldFeedback.Clear(PrintModeChoice);
        if (PrintModeChoice.SelectedIndex < 0)
        {
            FieldFeedback.Reject(PrintModeChoice, "اختر شكل الطباعة.");
            return;
        }
        if (rows.Count == 0) return;
        if (PrintModeChoice.SelectedIndex == 0)
        {
            ReportTitleInput.EditValue = null;
            ReportTitleFlyout.IsOpen = true;
            return;
        }
        string title = PrintModeChoice.SelectedIndex == 1
            ? "عقود المباني بحسب التاريخ"
            : "عقود المباني بحسب المستفيد";
        ShowPrintPreview(title);
    }

    // يطلب عنوان الكشف عند اختيار طباعة التقرير الحالي ثم يفتح معاينته.
    private void ConfirmTitle_Click(object sender, RoutedEventArgs e)
    {
        FieldFeedback.Clear(ReportTitleInput);
        string title = ReportTitleInput.EditValue?.ToString()?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            FieldFeedback.Reject(ReportTitleInput, "أدخل عنوان الكشف.");
            return;
        }
        ReportTitleFlyout.IsOpen = false;
        ShowPrintPreview($"عقود المباني {BuildingLabel} — {title}");
    }

    private void CancelTitle_Click(object sender, RoutedEventArgs e) => ReportTitleFlyout.IsOpen = false;

    // ينشئ المعاينة من صفوف النتائج الحالية مع ترتيب الطباعة المختار.
    private void ShowPrintPreview(string title)
    {
        ReleasePrint();
        XtraReport? report = null;
        try
        {
            // يأخذ تفاصيل العقود من مجموعات المباني المعروضة في الجدول، ثم يطبق ترتيب الطباعة المختار.
            var displayedRows = buildingGroups.SelectMany(group => group.Contracts);
            var ordered = PrintModeChoice.SelectedIndex == 2
                ? displayedRows.OrderBy(item => item.Beneficiary, StringComparer.CurrentCulture)
                    .ThenByDescending(item => item.Date).ToList()
                : displayedRows.OrderByDescending(item => item.Date).ToList();
            // يجمع بيانات كل تقرير فرعي حسب الفرع والمبنى قبل التاريخ أو المستفيد.
            if (data.IsBranchReportScope)
                ordered = PrintModeChoice.SelectedIndex switch
                {
                    1 => displayedRows.OrderBy(item => item.BranchId).ThenBy(item => item.BuildingId)
                        .ThenBy(item => item.Date).ThenBy(item => item.Id).ToList(),
                    2 => displayedRows.OrderBy(item => item.BranchId).ThenBy(item => item.BuildingId)
                        .ThenBy(item => item.Beneficiary, StringComparer.CurrentCulture)
                        .ThenByDescending(item => item.Date).ToList(),
                    _ => displayedRows.OrderBy(item => item.BranchId).ThenBy(item => item.BuildingId)
                        .ThenByDescending(item => item.Date).ThenBy(item => item.Id).ToList()
                };

            // يحمل القالب المحفوظ في مجلد التشغيل، ويحوّل مسارات EF القديمة إلى خصائص صفوف الشاشة.
            string templateName = PrintModeChoice.SelectedIndex switch
            {
                0 => "owned_contrect_group_build.repx",
                1 => "owned_contrect_group_date.repx",
                2 => "owned_contrect_group_benef.repx",
                _ => throw new InvalidOperationException("يرجى تحديد نوع التقرير")
            };
            // تستخدم تقارير الفروع القالب الأصلي branch_owned المقابل، أما التقارير المعتادة فتبقى على قالبها الحالي.
            if (data.IsBranchReportScope) templateName = "branch_" + templateName;
            string templatePath = Path.Combine(AppContext.BaseDirectory, "Reports", templateName);
            var expressionBindings = new Dictionary<string, string>
            {
                ["[Cont_data]"] = "[Contract]",
                ["[T_Benef].[Benef]"] = "[Beneficiary]",
                ["[Cont_date]"] = "[DateText]",
                ["[Branch_ID]"] = "[BranchName]",
                ["[T_OwnedPremise].[T_Inventory_Location].[In_Location]"] = "[Premise]",
                // يربط المسميات الإدارية المحسوبة في كيان المقر بخصائص صف التقرير المسطح.
                ["[T_OwnedPremise].[Unituserdrop]"] = "[UnitHead]",
                ["[T_OwnedPremise].[mangordep]"] = "[DepartmentName]",
                ["[T_OwnedPremise].[deporunit]"] = "[UnitName]",
                ["[T_OwnedPremise].[T_Inventory_Location].[T_Location].[Branch].[Branch]"] = "[BranchName]",
                ["[T_OwnedPremise].[depuserdrop]"] = "[DepartmentHead]"
            };
            var groupBindings = new Dictionary<string, string>
            {
                ["RentalPremises_ID"] = nameof(PremisesData.OwnedContractReportRow.BuildingId),
                ["BuildingId"] = nameof(PremisesData.OwnedContractReportRow.BuildingId),
                ["Branch_ID"] = nameof(PremisesData.OwnedContractReportRow.BranchId),
                ["Date_Input"] = nameof(PremisesData.OwnedContractReportRow.Date),
                ["Beneficiary"] = nameof(PremisesData.OwnedContractReportRow.Beneficiary)
            };
            report = OwnedContractsReport.LoadTemplate(templatePath, ordered, expressionBindings, groupBindings);
            PremisesReportLabels.SetBuildingKind(report, kind == PremisesKind.Rented);
            report.DisplayName = title;
            if (PrintModeChoice.SelectedIndex == 0)
            {
                // يضيف فراغًا بسيطًا بعد تفاصيل كل مبنى في نسخة التقرير المحمّلة، دون تعديل ملف القالب.
                report.Bands.Add(new GroupFooterBand
                {
                    Name = "OwnedContractsBuildingSpacingFooter",
                    Level = 1,
                    HeightF = 18
                });
            }

            // نستبدل علامة العنوان المخصصة فقط، ولا نكتب فوق حقول الإدارة والوحدة المرتبطة بالقالب.
            if (report.FindControl("xrLabel10", true) is XRLabel titleLabel
                && titleLabel.Text.Contains("[[reporttitle]]", StringComparison.Ordinal))
                titleLabel.Text = titleLabel.Text.Replace("[[reporttitle]]", title, StringComparison.Ordinal);

            // يظهر توقيع رئيس الإدارة في القالب داخل تذييل الصفحة، لذا نخفيه عن كل الصفحات عدا الأخيرة.
            if (report.FindControl("Textbox44", true) is XRControl departmentHeadSignature)
                departmentHeadSignature.PrintOnPage += (_, args) =>
                {
                    if (args.PageCount > 0 && args.PageIndex != args.PageCount - 1)
                        args.Cancel = true;
                };

            // ينشئ صفحات المستند قبل تسليم التقرير للمعاينة كي لا تظهر صفحة الطباعة فارغة.
            report.CreateDocument();
            printReport = report;
            report = null;
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            // نحرر أي مستند جزئي عند فشل توليد الصفحات، ثم نعرض سبب المشكلة للمستخدم.
            report?.Dispose();
            ReleasePrint();
            UiMessages.Show(this, "تعذر إعداد تقرير العقود", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يفصل المعاينة عن التقرير عند إغلاق اللوحة لإطلاق موارد الطباعة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    #region إغلاق شاشة التقرير
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (PrintFlyout.IsOpen) PrintFlyout.IsOpen = false;
        else if (ReportTitleFlyout.IsOpen) ReportTitleFlyout.IsOpen = false;
        else Close();
        e.Handled = true;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        closed = true;
        lifetime.Cancel();
        ReportTitleFlyout.IsOpen = false;
        PrintFlyout.IsOpen = false;
        ReleasePrint();
    }
    #endregion
}

