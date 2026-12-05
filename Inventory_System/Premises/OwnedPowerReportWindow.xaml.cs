using DevExpress.Data.Filtering;
using DevExpress.Xpf.Editors.Helpers;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.Models;
using Inventory_System.reports;
using MahApps.Metro.Controls;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Premises;

public partial class OwnedPowerReportWindow : MetroWindow
{
    #region حالة شاشة التقرير
    private PremisesData data;
    private readonly PremisesKind kind;
    private readonly CancellationTokenSource lifetime = new();
    private List<PremisesData.OwnedPowerReportRow> rows = [];
    private List<PremisesData.OwnedPowerBuildingGroup> buildingGroups = [];
    private XtraReport? printReport;
    private bool busy;
    private bool scopeLoading;
    private bool branchScopeAvailable = true;
    private bool closed;

    internal OwnedPowerReportWindow(PremisesData premisesData, PremisesKind kind = PremisesKind.Owned)
    {
        data = premisesData;
        this.kind = kind;
        InitializeComponent();
        // يضبط اسم الشاشة حسب نوع المقر مع الحفاظ على قالب التقرير نفسه.
        Title = Title.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        ReportHeading.Text = ReportHeading.Text.Replace("المملوكة", BuildingLabel, StringComparison.Ordinal);
        PowerGrid.ItemsSource = buildingGroups;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; lifetime.Cancel(); ReleasePrint(); lifetime.Dispose(); };
    }

    private string BuildingLabel => kind == PremisesKind.Rented ? "المؤجرة" : "المملوكة";
    private bool CanViewReports => !closed && data.CanViewReport(kind);
    #endregion

    #region تهيئة المرشحات والبحث
    // يتحقق من صلاحية التقرير ويجهز قائمة المباني وخيارات قوالب الكهرباء.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanViewReports)
        {
            UiMessages.Show(this, "تقارير الكهرباء", "لا تملك صلاحية عرض تقارير هذا النوع من المقرات.",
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
            PrintModeChoice.ItemsSource = new[] { "طباعة الكشف الحالي حسب المبنى", "طباعة بحسب التاريخ", "طباعة بحسب رقم العداد" };
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل معايير التقرير", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يطبّع بدايات الكلمات العربية أثناء البحث في قائمة المباني.
    private void ArabicLookup_SubstituteDisplayFilter(object sender, SubstituteDisplayFilterEventArgs e)
    {
        string normalized = ArabicGridSearch.Normalize(e.DisplayText);
        if (normalized.Length == 0) return;
        e.DisplayFilter = new FunctionOperator(FunctionOperatorType.StartsWith,
            new OperandProperty(nameof(T_Inventory_Location.In_Location)), new OperandValue(normalized));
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
        PowerGrid.ItemsSource = buildingGroups;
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
        MeterInput.IsEnabled = MeterFilterCheck.IsChecked == true;
    }

    // يحول الأرقام العربية إلى أرقام غربية قبل قراءة رقم العداد.
    private static string NormalizeDigits(string value)
    {
        char[] digits = value.Trim().Select(character => character switch
        {
            >= '٠' and <= '٩' => (char)('0' + character - '٠'),
            >= '۰' and <= '۹' => (char)('0' + character - '۰'),
            _ => character
        }).ToArray();
        return new string(digits);
    }

    // يتحقق من المرشحات الاختيارية ثم يعرض فواتير الكهرباء ضمن مجموعات المباني.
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
        FieldFeedback.Clear(MeterInput);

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

        long? meterNumber = null;
        if (MeterFilterCheck.IsChecked == true)
        {
            string meterText = NormalizeDigits(MeterInput.EditValue?.ToString() ?? string.Empty);
            if (!long.TryParse(meterText, NumberStyles.None, CultureInfo.InvariantCulture, out long parsedMeter))
            {
                StatusText.Text = "أدخل رقم العداد بالأرقام الصحيحة.";
                FieldFeedback.Reject(MeterInput, "أدخل رقم العداد.");
                return;
            }
            meterNumber = parsedMeter;
        }

        busy = true;
        SearchButton.IsEnabled = PrintButton.IsEnabled = false;
        StatusText.Text = "جارٍ تحميل فواتير الكهرباء…";
        try
        {
            var token = lifetime.Token;
            rows = await data.SearchOwnedPowerInvoicesAsync(kind, premise, from, to, meterNumber, token);
            if (closed || token.IsCancellationRequested) return;
            buildingGroups = rows.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId })
                .Select(group => new PremisesData.OwnedPowerBuildingGroup(group.Key.BuildingId,
                    group.First().Premise, group.ToList()) { BranchName = PremisesData.GetBranchName(group.Key.BranchId) })
                .OrderBy(group => group.Name, StringComparer.CurrentCulture).ToList();
            PowerGrid.ItemsSource = buildingGroups;
            ExpandBuildingDetails();
            PrintButton.IsEnabled = rows.Count > 0;
            decimal invoiceTotal = rows.Sum(invoice => invoice.InvoiceAmount);
            decimal latestDebtTotal = rows.Sum(invoice => invoice.LatestDebtContribution);
            StatusText.Text = rows.Count == 0 ? "لا توجد فواتير مطابقة للمعايير."
                : $"عدد المباني: {buildingGroups.Count:N0}  •  عدد الفواتير: {rows.Count:N0}  •  إجمالي الفواتير: {FormatPowerNumber(invoiceTotal)}  •  آخر دين للعدادات: {FormatPowerNumber(latestDebtTotal)}";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تنفيذ تقرير الكهرباء", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            busy = false;
            if (!closed) SearchButton.IsEnabled = true;
        }
    }

    // يفتح جدول الفواتير أسفل كل مبنى بعد ظهور الصفوف الرئيسية.
    private void ExpandBuildingDetails() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        if (closed) return;
        for (int visibleIndex = 0; visibleIndex < buildingGroups.Count; visibleIndex++)
        {
            int rowHandle = PowerGrid.GetRowHandleByVisibleIndex(visibleIndex);
            if (rowHandle >= 0) PowerGrid.ExpandMasterRow(rowHandle);
        }
    }));
    #endregion

    #region قوالب الطباعة ومعاينة الكهرباء
    // يطلب عنوانًا مخصصًا للكشف أو يفتح مباشرة أحد القالبين المصنفين.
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
        ShowPrintPreview(PrintModeChoice.SelectedIndex == 1
            ? $"فواتير الكهرباء للمباني {BuildingLabel} بحسب التاريخ"
            : $"فواتير الكهرباء للمباني {BuildingLabel} بحسب رقم العداد");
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
        ShowPrintPreview($"فواتير الكهرباء للمباني {BuildingLabel} — {title}");
    }

    private void CancelTitle_Click(object sender, RoutedEventArgs e) => ReportTitleFlyout.IsOpen = false;

    // يمرر صفوف الشاشة إلى القالب المختار ويحسِب قيم ملخص كل مجموعة من البيانات ذاتها.
    private void ShowPrintPreview(string title)
    {
        ReleasePrint();
        XtraReport? report = null;
        try
        {
            IEnumerable<PremisesData.OwnedPowerReportRow> displayRows = buildingGroups.SelectMany(group => group.Invoices);
            var ordered = PrintModeChoice.SelectedIndex switch
            {
                1 => displayRows.OrderBy(invoice => invoice.InvoiceDate).ThenBy(invoice => invoice.Premise, StringComparer.CurrentCulture).ToList(),
                2 => displayRows.OrderBy(invoice => invoice.MeterNumber).ThenByDescending(invoice => invoice.InvoiceDate).ToList(),
                _ => displayRows.OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
                    .ThenBy(invoice => invoice.MeterNumber).ThenByDescending(invoice => invoice.InvoiceDate).ToList()
            };
            // يحافظ ترتيب صفوف الفرع على تجاور الفرع ثم المبنى قبل مجموعة التاريخ أو العداد.
            if (data.IsBranchReportScope)
                ordered = PrintModeChoice.SelectedIndex switch
                {
                    1 => displayRows.OrderBy(invoice => invoice.BranchId).ThenBy(invoice => invoice.BuildingId)
                        .ThenBy(invoice => invoice.InvoiceDate).ThenBy(invoice => invoice.Id).ToList(),
                    2 => displayRows.OrderBy(invoice => invoice.BranchId).ThenBy(invoice => invoice.BuildingId)
                        .ThenBy(invoice => invoice.MeterNumber).ThenByDescending(invoice => invoice.InvoiceDate).ToList(),
                    _ => displayRows.OrderBy(invoice => invoice.BranchId).ThenBy(invoice => invoice.BuildingId)
                        .ThenBy(invoice => invoice.MeterNumber).ThenByDescending(invoice => invoice.InvoiceDate).ToList()
                };

            string templateName = PrintModeChoice.SelectedIndex switch
            {
                0 => "owned_power_group_build.repx",
                1 => "owned_power_group_date.repx",
                2 => "owned_power_group_counter.repx",
                _ => throw new InvalidOperationException("يرجى تحديد نوع التقرير.")
            };
            // تستخدم تقارير الفروع القالب الأصلي branch_owned المقابل، أما التقارير المعتادة فتبقى على قالبها الحالي.
            if (data.IsBranchReportScope) templateName = "branch_" + templateName;
            string templatePath = Path.Combine(AppContext.BaseDirectory, "Reports", templateName);
            var expressionBindings = new Dictionary<string, string>
            {
                ["[To_Date]"] = "[ToDateText]", ["[From_Date]"] = "[FromDateText]",
                ["[debts_value]"] = "[DebtValueText]", ["[R_powerVal]"] = "[InvoiceAmountText]",
                ["[Date_Input]"] = "[DateText]", ["[Power_inv]"] = "[InvoiceNumber]",
                ["[Water_inv]"] = "[InvoiceNumber]", ["[power_Read]"] = "[CurrentReadingText]",
                ["[Water_Read]"] = "[CurrentReadingText]", ["[R_power]"] = "[MeterNumber]",
                ["[T_OwnedPremise].[Unituserdrop]"] = "[UnitHead]",
                ["[T_OwnedPremise].[mangordep]"] = "[DepartmentName]",
                ["[T_OwnedPremise].[T_Inventory_Location].[Address]"] = "[Address]",
                ["[T_OwnedPremise].[T_Inventory_Location].[In_Location]"] = "[Premise]",
                ["[T_OwnedPremise].[T_Inventory_Location].[T_Location].[Branch].[Branch]"] = "[BranchName]",
                ["[T_OwnedPremise].[depuserdrop]"] = "[DepartmentHead]",
                ["[T_OwnedPremise].[T_OwnedPremises_Contrects].[T_Benef].[Benef]"] = "[Beneficiary]"
            };
            var groupBindings = new Dictionary<string, string>
            {
                ["RentalPremises_ID"] = nameof(PremisesData.OwnedPowerReportRow.BuildingId),
                    ["Date_Input"] = nameof(PremisesData.OwnedPowerReportRow.InvoiceDate),
                    ["R_power"] = nameof(PremisesData.OwnedPowerReportRow.MeterNumber),
                    ["R_Water"] = nameof(PremisesData.OwnedPowerReportRow.MeterNumber),
                    ["Branch_ID"] = nameof(PremisesData.OwnedPowerReportRow.BranchId),
                    ["BuildingId"] = nameof(PremisesData.OwnedPowerReportRow.BuildingId)
            };
            report = OwnedContractsReport.LoadTemplate(templatePath, ordered, expressionBindings, groupBindings);
            PremisesReportLabels.SetBuildingKind(report, kind == PremisesKind.Rented);
            report.DisplayName = title;
            if (report.FindControl("xrLabel10", true) is XRLabel titleLabel
                && titleLabel.Text.Contains("[[reporttitle]]", StringComparison.Ordinal))
                titleLabel.Text = titleLabel.Text.Replace("[[reporttitle]]", title, StringComparison.Ordinal);

            // يقرأ رأس القالب المستفيد الحالي من عقد المبنى، حتى لا يعتمد على سجل فاتورة الكهرباء.

            // يربط ملخص القيمة بمجموع الفواتير، وملخص الدين بأحدث دين لكل عداد دون جمع قيم الدين القديمة.
            if (data.IsBranchReportScope)
                OwnedContractsReport.BindTemplateTotals(report, nameof(PremisesData.OwnedPowerReportRow.InvoiceAmount),
                    nameof(PremisesData.OwnedPowerReportRow.LatestDebtContribution));
            else
            {
                BindGroupTotal(report, "xrLabel16", nameof(PremisesData.OwnedPowerReportRow.InvoiceAmount));
                BindGroupTotal(report, "xrLabel14", nameof(PremisesData.OwnedPowerReportRow.LatestDebtContribution));
                // يطبع تذييل التقرير إجمالي كل النتائج، مستقلًا عن المجاميع التي تظهر لكل مجموعة.
                BindReportTotal(report, "GrandTotalInvoices", nameof(PremisesData.OwnedPowerReportRow.InvoiceAmount));
                BindReportTotal(report, "GrandTotalDebt", nameof(PremisesData.OwnedPowerReportRow.LatestDebtContribution));
            }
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
            UiMessages.Show(this, "تعذر إعداد تقرير الكهرباء", ex.Message,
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
                args.Text = FormatPowerNumber(number);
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
    private static string FormatPowerNumber(decimal value) =>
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


