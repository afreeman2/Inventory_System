using DevExpress.Data.Filtering;
using DevExpress.Xpf.Editors.Helpers;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.Models;
using Inventory_System.reports;
using Inventory_System.support_Data;
using MahApps.Metro.Controls;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Premises;

public partial class OwnedServiceReportWindow : MetroWindow
{
    #region حالة شاشة التقرير
    private PremisesData data;
    private readonly PremisesKind kind;
    private readonly CancellationTokenSource lifetime = new();
    private List<PremisesData.OwnedServiceReportRow> rows = [];
    private List<PremisesData.OwnedServiceBuildingGroup> buildingGroups = [];
    private XtraReport? printReport;
    private bool busy;
    private bool scopeLoading;
    private bool branchScopeAvailable = true;
    private bool closed;

    internal OwnedServiceReportWindow(PremisesData premisesData, PremisesKind kind = PremisesKind.Owned)
    {
        data = premisesData;
        this.kind = kind;
        InitializeComponent();
        // يضبط اسم الشاشة حسب نوع المقر مع الحفاظ على قالب التقرير نفسه.
        Title = Title.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        ReportHeading.Text = ReportHeading.Text.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        ServiceGrid.ItemsSource = buildingGroups;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; lifetime.Cancel(); ReleasePrint(); lifetime.Dispose(); };
    }

    private string BuildingLabel => kind == PremisesKind.Rented ? "المؤجرة" : "المملوكة";
    private bool CanViewReports => !closed && data.CanViewReport(kind);
    #endregion

    #region تهيئة المرشحات والبحث
    // يتحقق من صلاحية التقرير ويجهز قائمة المباني وخيارات قوالب شركات الخدمات.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewReports)
        {
            UiMessages.Show(this, "تقارير شركات الخدمات", "لا تملك صلاحية عرض تقارير هذا النوع من المقرات.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        busy = true;
        try
        {
            // يقتصر مرشح الفرع وقائمة الفروع على واجهات تقارير الفروع فقط.
            bool showBranchFilter = data.IsBranchReportScope && PremisesData.CanAccessBranchReports;
            BranchFilterPanel.Visibility = showBranchFilter ? Visibility.Visible : Visibility.Collapsed;
            BranchChoice.ItemsSource = showBranchFilter ? await data.LoadBranchesAsync(lifetime.Token) : Array.Empty<T_Branch>();
            PremiseChoice.ItemsSource = await data.LoadLocationsAsync(kind, lifetime.Token);
            CompanyChoice.ItemsSource = await data.LoadOwnedServiceLookupAsync(false, lifetime.Token);
            TypeChoice.ItemsSource = await data.LoadOwnedServiceLookupAsync(true, lifetime.Token);
            PrintModeChoice.ItemsSource = new[] { "طباعة الكشف الحالي حسب المبنى", "طباعة بحسب التاريخ", "طباعة بحسب شركة الخدمات", "طباعة بحسب نوع التعاقد" };
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل معايير التقرير", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يطبّع بدايات الكلمات العربية في قوائم المبنى والشركة ونوع التعاقد.
    private void ArabicLookup_SubstituteDisplayFilter(object sender, SubstituteDisplayFilterEventArgs e)
    {
        string normalized = ArabicGridSearch.Normalize(e.DisplayText);
        if (normalized.Length == 0) return;
        string displayField = sender == PremiseChoice ? nameof(T_Inventory_Location.In_Location)
            : sender == CompanyChoice ? nameof(ServiceLookupEntry.Name) : nameof(ServiceLookupEntry.Name);
        e.DisplayFilter = new FunctionOperator(FunctionOperatorType.StartsWith,
            new OperandProperty(displayField), new OperandValue(normalized));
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
        ServiceGrid.ItemsSource = buildingGroups;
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
            CompanyChoice.SelectedItem = null;
            TypeChoice.SelectedItem = null;
            CompanyChoice.ItemsSource = await data.LoadOwnedServiceLookupAsync(false, lifetime.Token);
            TypeChoice.ItemsSource = await data.LoadOwnedServiceLookupAsync(true, lifetime.Token);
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
        CompanyChoice.IsEnabled = CompanyFilterCheck.IsChecked == true;
        TypeChoice.IsEnabled = TypeFilterCheck.IsChecked == true;
    }

    // يتحقق من المرشحات الاختيارية ثم يعرض عقود شركات الخدمات ضمن مجموعات المباني.
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (busy || scopeLoading || !CanViewReports) return;
        if (BranchFilterCheck.IsChecked == true && !PremisesData.CanAccessBranchReports) return;
        // يمنع طباعة نتائج البحث السابق إذا كانت المرشحات الجديدة غير مكتملة.
        rows = [];
        buildingGroups = [];
        ServiceGrid.ItemsSource = buildingGroups;
        PrintButton.IsEnabled = false;
        StatusText.Text = string.Empty;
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
        FieldFeedback.Clear(CompanyChoice);
        FieldFeedback.Clear(TypeChoice);

        T_Inventory_Location? premise = null;
        if (BuildingFilterCheck.IsChecked == true)
        {
            if (PremiseChoice.SelectedItem is not T_Inventory_Location selectedPremise)
            {
                StatusText.Text = "اختر المبنى لتفعيل التصفية به.";
                FieldFeedback.Reject(PremiseChoice, "اختر المبنى المطلوب عرضه.");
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

        int? companyId = null;
        if (CompanyFilterCheck.IsChecked == true)
        {
            if (CompanyChoice.SelectedItem is not ServiceLookupEntry selectedCompany)
            {
                StatusText.Text = "اختر شركة الخدمات لتفعيل البحث بها.";
                FieldFeedback.Reject(CompanyChoice, "اختر شركة الخدمات المطلوبة.");
                return;
            }
            companyId = selectedCompany.Id;
        }

        int? typeId = null;
        if (TypeFilterCheck.IsChecked == true)
        {
            if (TypeChoice.SelectedItem is not ServiceLookupEntry selectedType)
            {
                StatusText.Text = "اختر نوع التعاقد لتفعيل البحث به.";
                FieldFeedback.Reject(TypeChoice, "اختر نوع التعاقد المطلوب.");
                return;
            }
            typeId = selectedType.Id;
        }

        busy = true;
        SearchButton.IsEnabled = PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ تحميل عقود شركات الخدمات…";
        try
        {
            var token = lifetime.Token;
            rows = await data.SearchOwnedServiceContractsAsync(kind, premise, from, to, companyId, typeId, token);
            if (closed || token.IsCancellationRequested) return;
            buildingGroups = rows.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId })
                .Select(group => new PremisesData.OwnedServiceBuildingGroup(group.Key.BuildingId,
                    group.First().Premise, group.ToList()) { BranchName = PremisesData.GetBranchName(group.Key.BranchId) })
                .OrderBy(group => group.Name, StringComparer.CurrentCulture).ToList();
            ServiceGrid.ItemsSource = buildingGroups;
            ExpandBuildingDetails();
            PrintButton.IsEnabled = rows.Count > 0;
            StatusText.Text = rows.Count == 0 ? "لا توجد عقود مطابقة للمعايير."
                : $"عدد المباني: {buildingGroups.Count:N0}  •  عدد عقود شركات الخدمات: {rows.Count:N0}  •  إجمالي قيمة العقود: {FormatContractValue(rows.Sum(contract => contract.ContractValue))}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تنفيذ تقرير شركات الخدمات", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            busy = false;
            if (!closed) SearchButton.IsEnabled = true;
        }
    }

    // يفتح جدول العقود أسفل كل مبنى بعد ظهور الصفوف الرئيسية.
    private void ExpandBuildingDetails() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (closed) return;
        for (int visibleIndex = 0; visibleIndex < buildingGroups.Count; visibleIndex++)
        {
            int rowHandle = ServiceGrid.GetRowHandleByVisibleIndex(visibleIndex);
            if (rowHandle >= 0) ServiceGrid.ExpandMasterRow(rowHandle);
        }
    }));
    #endregion

    #region قوالب الطباعة ومعاينة شركات الخدمات
    // يطلب عنوانًا مخصصًا للمبنى أو يفتح أحد قوالب التاريخ والشركة والنوع.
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
        ShowPrintPreview(PrintModeChoice.SelectedIndex switch
        {
            1 => "عقود شركات الخدمات بحسب التاريخ",
            2 => "عقود شركات الخدمات بحسب شركة الخدمات",
            _ => "عقود شركات الخدمات بحسب نوع التعاقد"
        });
    }

    // يتحقق من العنوان ويستخدمه في قالب الكشف الحالي.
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
        ShowPrintPreview($"عقود شركات الخدمات للمباني {BuildingLabel} — {title}");
    }

    private void CancelTitle_Click(object sender, RoutedEventArgs e) => ReportTitleFlyout.IsOpen = false;

    // يمرر صفوف الشاشة إلى القالب المختار ويحسِب قيم ملخص كل مجموعة من البيانات ذاتها.
    private void ShowPrintPreview(string title)
    {
        ReleasePrint();
        XtraReport? report = null;
        try
        {
            IEnumerable<PremisesData.OwnedServiceReportRow> displayRows = buildingGroups.SelectMany(group => group.Contracts);
            var ordered = PrintModeChoice.SelectedIndex switch
            {
                1 => displayRows.OrderBy(contract => contract.DateInput).ThenBy(contract => contract.Premise, StringComparer.CurrentCulture).ToList(),
                2 => displayRows.OrderBy(contract => contract.ServiceCompany, StringComparer.CurrentCulture)
                    .ThenBy(contract => contract.Premise, StringComparer.CurrentCulture).ThenByDescending(contract => contract.DateInput).ToList(),
                3 => displayRows.OrderBy(contract => contract.ContractType, StringComparer.CurrentCulture)
                    .ThenBy(contract => contract.Premise, StringComparer.CurrentCulture).ThenByDescending(contract => contract.DateInput).ToList(),
                _ => displayRows.OrderBy(contract => contract.Premise, StringComparer.CurrentCulture)
                    .ThenBy(contract => contract.ServiceCompany, StringComparer.CurrentCulture)
                    .ThenBy(contract => contract.ContractType, StringComparer.CurrentCulture).ThenByDescending(contract => contract.DateInput).ToList()
            };
            // يرتب تقرير الفرع بحسب الفرع والمبنى أولًا، ثم شركة الخدمات أو النوع أو التاريخ المختار.
            if (data.IsBranchReportScope)
                ordered = PrintModeChoice.SelectedIndex switch
                {
                    1 => displayRows.OrderBy(contract => contract.BranchId).ThenBy(contract => contract.BuildingId)
                        .ThenBy(contract => contract.DateInput).ThenBy(contract => contract.Id).ToList(),
                    2 => displayRows.OrderBy(contract => contract.BranchId).ThenBy(contract => contract.BuildingId)
                        .ThenBy(contract => contract.ServiceCompanyId).ThenBy(contract => contract.DateInput).ToList(),
                    3 => displayRows.OrderBy(contract => contract.BranchId).ThenBy(contract => contract.BuildingId)
                        .ThenBy(contract => contract.ContractTypeId).ThenBy(contract => contract.DateInput).ToList(),
                    _ => displayRows.OrderBy(contract => contract.BranchId).ThenBy(contract => contract.BuildingId)
                        .ThenBy(contract => contract.DateInput).ThenBy(contract => contract.ServiceCompanyId)
                        .ThenBy(contract => contract.ContractTypeId).ToList()
                };

            string templateName = PrintModeChoice.SelectedIndex switch
            {
                0 => "owned_sevice_group_build.repx",
                1 => "owned_sevice_group_date.repx",
                2 => "owned_sevice_group_comp.repx",
                3 => "owned_sevice_group_type.repx",
                _ => throw new InvalidOperationException("يرجى تحديد نوع التقرير.")
            };
            // تستخدم تقارير الفروع القالب الأصلي branch_owned المقابل، أما التقارير المعتادة فتبقى على قالبها الحالي.
            if (data.IsBranchReportScope) templateName = "branch_" + templateName;
            string templatePath = Path.Combine(AppContext.BaseDirectory, "Reports", templateName);
            // يحمّل القالب صفوف شركات الخدمات ويحوّل مفاتيح التجميع القديمة إلى خصائص العرض المسطحة.
            var fieldBindings = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["[Date_Input]"] = "[DateText]", ["[From_Date]"] = "[FromDateText]", ["[To_Date]"] = "[ToDateText]",
                ["[Branch_ID]"] = "[BranchName]",
                // تربط أسماء الشركة والنوع والقيمة كما تظهر في القالب المعدل بخصائص صف الخدمة المعروض.
                ["[T_Service_Compny].[Service_Compny]"] = "[ServiceCompany]",
                ["[T_Sevice_Compny_Type].[Sevice_Compny_Type]"] = "[ContractType]",
                ["[INS_Value]"] = "[ContractValueText]",
                ["[debts_value]"] = "[Beneficiary]", ["[Power_inv]"] = "[ContractType]", ["[Water_inv]"] = "[ContractType]",
                ["[power_Read]"] = "[ServiceCompany]", ["[Water_Read]"] = "[ServiceCompany]",
                ["[R_power]"] = "[Address]", ["[R_Water]"] = "[Address]", ["[R_powerVal]"] = "[ContractValueText]",
                ["[Water_Value]"] = "[ContractValueText]", ["[T_OwnedPremise].[depuserdrop]"] = "[DepartmentHead]",
                ["[T_OwnedPremise].[mangordep]"] = "[DepartmentName]", ["[T_OwnedPremise].[Unituserdrop]"] = "[UnitHead]",
                ["[T_OwnedPremise].[T_Inventory_Location].[Address]"] = "[Address]",
                ["[T_OwnedPremise].[T_Inventory_Location].[In_Location]"] = "[Premise]",
                ["[T_OwnedPremise].[T_Inventory_Location].[T_Location].[Branch].[Branch]"] = "[BranchName]",
                ["[T_OwnedPremise].[T_OwnedPremises_Contrects].[T_Benef].[Benef]"] = "[Beneficiary]",
                ["sumRecordNumber()"] = "[ContractNumber]"
            };
            var groupBindings = PrintModeChoice.SelectedIndex switch
            {
                0 => new Dictionary<string, string> { ["RentalPremises_ID"] = nameof(PremisesData.OwnedServiceReportRow.BuildingId) },
                1 => new Dictionary<string, string> { ["Date_Input"] = nameof(PremisesData.OwnedServiceReportRow.DateInput) },
                2 => new Dictionary<string, string> { ["R_power"] = nameof(PremisesData.OwnedServiceReportRow.ServiceCompany) },
                _ => new Dictionary<string, string> { ["R_power"] = nameof(PremisesData.OwnedServiceReportRow.ContractType) }
            };
            groupBindings["Branch_ID"] = nameof(PremisesData.OwnedServiceReportRow.BranchId);
            groupBindings["BuildingId"] = nameof(PremisesData.OwnedServiceReportRow.BuildingId);
            groupBindings["Service_Compny_ID"] = nameof(PremisesData.OwnedServiceReportRow.ServiceCompanyId);
            groupBindings["Sevice_Compny_Type_ID"] = nameof(PremisesData.OwnedServiceReportRow.ContractTypeId);
            report = OwnedContractsReport.LoadTemplate(templatePath, ordered, fieldBindings, groupBindings);
            PremisesReportLabels.SetBuildingKind(report, kind == PremisesKind.Rented);
            report.DisplayName = title;
            if (PrintModeChoice.SelectedIndex is 2 or 3)
            {
                // يعرض رأس مجموعة الشركة أو النوع بدل تسمية العداد الموجودة في القالب المصدر.
                if (report.FindControl("xrLabel21", true) is XRLabel categoryCaption)
                    categoryCaption.Text = PrintModeChoice.SelectedIndex == 2 ? "شركة الخدمات:" : "نوع التعاقد:";
                if (report.FindControl("xrLabel18", true) is XRLabel categoryValue)
                {
                    categoryValue.ExpressionBindings.Clear();
                    categoryValue.DataBindings.Clear();
                    categoryValue.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", nameof(XRControl.Text),
                        PrintModeChoice.SelectedIndex == 2 ? "[ServiceCompany]" : "[ContractType]"));
                }
            }
            if (report.FindControl("xrLabel10", true) is XRLabel titleLabel
                && titleLabel.Text.Contains("[[reporttitle]]", StringComparison.Ordinal))
                titleLabel.Text = titleLabel.Text.Replace("[[reporttitle]]", title, StringComparison.Ordinal);

            // يجمع قيمة العقود ويخفي خانة الدين القديمة التي لا تخص سجلات الخدمات.
            if (data.IsBranchReportScope)
                OwnedContractsReport.BindTemplateTotals(report, nameof(PremisesData.OwnedServiceReportRow.ContractValue), null);
            else
            {
                BindGroupTotal(report, "xrLabel16", nameof(PremisesData.OwnedServiceReportRow.ContractValue));
                BindReportTotal(report, "GrandTotalInvoices", nameof(PremisesData.OwnedServiceReportRow.ContractValue));
                foreach (string name in new[] { "xrLabel14", "xrLabel15", "GrandTotalDebt", "GrandTotalDebtCaption" })
                    if (report.FindControl(name, true) is XRControl oldDebtControl) oldDebtControl.Visible = false;
            }
            if (report.FindControl("GrandTotalInvoicesCaption", true) is XRLabel totalCaption)
                totalCaption.Text = "إجمالي قيمة العقود:";
            if (report.FindControl("xrLabel17", true) is XRLabel groupCaption)
                groupCaption.Text = "إجمالي قيمة العقود:";
            if (report.FindControl("Textbox44", true) is XRControl departmentHeadSignature)
                departmentHeadSignature.PrintOnPage += (_, args) =>
                {
                    if (args.PageCount > 0 && args.PageIndex != args.PageCount - 1) args.Cancel = true;
                };

            report.CreateDocument();
            printReport = report;
            report = null;
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            report?.Dispose();
            ReleasePrint();
            UiMessages.Show(this, "تعذر إعداد تقرير شركات الخدمات", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يضيف تعبير ملخص إلى رأس المجموعة في القالب الحالي.
    private static void BindGroupTotal(XtraReport report, string controlName, string fieldName)
    {
        if (report.FindControl(controlName, true) is not XRLabel label) return;
        // نربط حقلًا رقميًا مباشرًا حتى يحسب DevExpress ملخص المجموعة كقيمة عددية فعلية.
        label.ExpressionBindings.Clear();
        label.DataBindings.Clear();
        label.DataBindings.Add(nameof(XRControl.Text), null, fieldName);
        label.Summary = new XRSummary { Func = SummaryFunc.Sum, Running = SummaryRunning.Group };
        label.TextFormatString = "{0}";
        ApplyNumberFormat(label);
    }

    // يجمع بيانات كل الصفوف المطبوعة في تذييل واحد بنهاية القالب.
    private static void BindReportTotal(XtraReport report, string controlName, string fieldName)
    {
        if (report.FindControl(controlName, true) is not XRLabel label) return;
        // نستخدم الربط العددي المباشر نفسه لإجمالي التقرير كله، مستقلًا عن إجمالي كل مجموعة.
        label.ExpressionBindings.Clear();
        label.DataBindings.Clear();
        label.DataBindings.Add(nameof(XRControl.Text), null, fieldName);
        label.Summary = new XRSummary { Func = SummaryFunc.Sum, Running = SummaryRunning.Report };
        label.TextFormatString = "{0}";
        ApplyNumberFormat(label);
    }

    // ينسق الملخص بعد اكتمال حساب DevExpress له، لأن قيمة الإجمالي لا تكون جاهزة في BeforePrint.
    private static void ApplyNumberFormat(XRLabel label)
    {
        label.SummaryCalculated += (_, args) =>
        {
            // نعدّل النص النهائي للملخص نفسه، بعد تطبيق التعبير والحساب، لإبقاء فواصل الآلاف والكسور المطلوبة.
            if (TryConvertReportNumber(args.Value, out decimal number))
                args.Text = FormatContractValue(number);
        };
    }

    private static bool TryConvertReportNumber(object? value, out decimal number)
    {
        if (value is decimal decimalValue)
        {
            number = decimalValue;
            return true;
        }
        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out number)
            || decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out number);
    }

    // يستخدم صفر خانات عشرية للأعداد الصحيحة وثلاث خانات ثابتة متى كان للعدد كسر.
    private static string FormatContractValue(decimal value) =>
        value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يفصل المعاينة عن التقرير عند إغلاق اللوحة لتحرير موارد الطباعة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    #region الإغلاق والتنظيف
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






