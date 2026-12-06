using System.Windows;
using System.Windows.Input;
using DevExpress.Data.Filtering;
using DevExpress.Xpf.Grid;
using DevExpress.XtraReports.UI;
using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Furniture;
using Inventory_System.Models;
using Inventory_System.Premises;
using Inventory_System.reports;
using MahApps.Metro.Controls;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.support_Data;

public partial class FurnitureTypeWindow : MetroWindow
{
    #region تهيئة النافذة ونطاق البيانات
    private readonly FurnitureDataStore store;
    private int? editingId;
    private bool busy;
    private XtraReport? printReport;
    private List<FurnitureCatalogRow> rows = [];

    private bool CanManage => PremisesSection.User?.forfut == true && App.location is not null;

    public FurnitureTypeWindow()
    {
        // تستخدم النافذة الفرع والموقع المسجلين للدخول وصلاحية إدارة الأثاث.
        var location = App.location ?? throw new InvalidOperationException("اختر موقع الدخول أولًا.");
        store = new FurnitureDataStore(OpenContext,
            new ServiceScope(location.Branch_ID, location.Location_ID, location.Location));
        InitializeComponent();
        AddButton.IsEnabled = CanManage;
        GenerateAllButton.IsEnabled = CanManage;
        Closing += (_, e) => e.Cancel |= busy;
        Closed += (_, _) => ReleasePrint();
    }

    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options ?? throw new InvalidOperationException("إعداد الاتصال غير جاهز."));
    }
    #endregion

    #region تحميل الجدول والبحث
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        await RunAsync(ReloadAsync, "تعذر تحميل بيانات الأثاث", MessageBoxImage.Error);
        AddName.Focus();
    }

    private async Task ReloadAsync()
    {
        // نستعيد تحديد الفئة بمعرّفها عند إعادة تحميل القوائم بعد الحفظ أو الحذف.
        var selectedClass = AddClass.SelectedValue;
        var classes = await store.LoadClassesAsync();
        var organization = T_Inventory_Location.GetOrganizationNames(App.location!.Branch_ID);
        var organizationHeads = T_Inventory_Location.GetOrganizationNamesuser(App.location.Branch_ID);
        rows = (await store.LoadCatalogAsync(true)).Select(row => row with
        {
            BranchName = App.Branch_Name ?? string.Empty,
            DepartmentName = organization.Department,
            UnitName = organization.Unit,
            UnitHead = organizationHeads.Unituser
        }).ToList();
        EditClass.ItemsSource = AddClass.ItemsSource = classes;
        AddClass.SelectedValue = selectedClass;
        ApplyClassFilter();
    }

    private void View_SearchStringToFilterCriteria(object sender, SearchStringToFilterCriteriaEventArgs e) =>
        ArabicGridSearch.ApplyLookup(e, FunctionOperatorType.Contains,
            ("SearchClassName", true), ("Barcode", false));

    private void Class_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (LookupGrid is not null) ApplyClassFilter();
    }

    private void ApplyClassFilter()
    {
        LookupGrid.ItemsSource = AddClass.SelectedValue is int id
            ? rows.Where(row => row.ClassId == id).ToList()
            : rows;
    }

    private void ClearClass_Click(object sender, RoutedEventArgs e)
    {
        if (!busy) AddClass.SelectedIndex = -1;
    }
    #endregion

    #region الإضافة وتعديل السجل داخل اللوحة
    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage || EditFlyout.IsOpen) return;
        // خانة الاسم تستخدم للبحث أثناء الكتابة وللإضافة عند تنفيذ الحفظ.
        await SaveAsync(null, AddName, AddName.SearchText, AddTypeCode, AddBarcode, AddClass);
    }

    // يفتح شاشة إدارة الفئات ثم يحدّث القائمة مع الحفاظ على الفئة المختارة إن بقيت موجودة.
    private async void OpenClasses_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage) return;
        object? selectedClass = AddClass.SelectedValue;
        new FurnitureClassWindow { Owner = this }.ShowDialog();
        await ReloadAsync();
        if (selectedClass is int classId && AddClass.ItemsSource is IEnumerable<FurnitureClassChoice> choices
            && choices.Any(choice => choice.Id == classId))
            AddClass.SelectedValue = classId;
    }

    private void EditRow_DoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedEdit();

    private void OpenSelectedEdit()
    {
        if (busy || !CanManage || EditFlyout.IsOpen || LookupGrid.SelectedItem is not FurnitureCatalogRow row) return;
        editingId = row.TypeId;
        EditName.Text = row.Name;
        EditTypeCode.Text = row.TypeCode;
        EditBarcode.Text = row.Barcode;
        EditClass.SelectedValue = row.ClassId;
        EditFlyout.IsOpen = true;
        EditName.Focus();
    }

    private async void SaveEdit_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage || editingId is not int id) return;
        await SaveAsync(id, EditName, EditName.Text, EditTypeCode, EditBarcode, EditClass);
    }

    private async Task SaveAsync(int? id, System.Windows.Controls.Control nameEditor, string? enteredName,
        System.Windows.Controls.TextBox typeCodeEditor, System.Windows.Controls.TextBox barcodeEditor,
        System.Windows.Controls.ComboBox classEditor)
    {
        // التحقق عند الحفظ يحدد أول خانة تحتاج تصحيحًا قبل استدعاء مخزن البيانات.
        FieldFeedback.Clear(nameEditor);
        FieldFeedback.Clear(typeCodeEditor);
        FieldFeedback.Clear(barcodeEditor);
        FieldFeedback.Clear(classEditor);
        var name = enteredName?.Trim() ?? "";
        if (!id.HasValue && classEditor.SelectedValue is not int)
        {
            FieldFeedback.Reject(classEditor, "اختر فئة الأثاث أولًا.");
            return;
        }
        if (name.Length is 0 or > 50)
        {
            FieldFeedback.Reject(nameEditor, "أدخل اسم نوع الأثاث بما لا يتجاوز 50 حرفًا.");
            return;
        }
        var barcode = barcodeEditor.Text.Trim();
        var typeCode = typeCodeEditor.Text.Trim();
        if (typeCode.Length is 0 or > 200)
        {
            FieldFeedback.Reject(typeCodeEditor, "أدخل ترميز الصنف بما لا يتجاوز 200 حرف.");
            return;
        }
        if (barcode.Length == 0)
        {
            FieldFeedback.Reject(barcodeEditor, "أدخل رقم الباركود.");
            return;
        }
        if (classEditor.SelectedValue is not int classId)
        {
            FieldFeedback.Reject(classEditor, "اختر فئة الأثاث.");
            return;
        }

        await RunAsync(async () =>
        {
            await store.SaveTypeAsync(id, name, typeCode, barcode, classId);
            if (id.HasValue) EditFlyout.IsOpen = false;
            else ClearAddFields();
            await ReloadAsync();
            if (id.HasValue)
                UiMessages.Show(this, "تعديل نوع الأثاث", "تم التعديل بنجاح.",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            AddName.Focus();
        }, "تعذر حفظ البيان", MessageBoxImage.Error);
    }

    private void ClearAddFields()
    {
        AddName.SearchText = null;
        FieldFeedback.Clear(AddName);
        AddTypeCode.Clear();
        FieldFeedback.Clear(AddTypeCode);
        AddBarcode.Clear();
        FieldFeedback.Clear(AddBarcode);
        FieldFeedback.Clear(AddClass);
    }

    private void EditFlyout_Changed(object sender, RoutedEventArgs e)
    {
        // التخلص من المسودة عند الإلغاء أو الإغلاق يترك بيانات الجدول كما هي.
        if (EditFlyout.IsOpen) return;
        editingId = null;
        EditName.Clear();
        FieldFeedback.Clear(EditName);
        EditTypeCode.Clear();
        FieldFeedback.Clear(EditTypeCode);
        EditBarcode.Clear();
        EditClass.SelectedIndex = -1;
        FieldFeedback.Clear(EditBarcode);
        FieldFeedback.Clear(EditClass);
        AddName.Focus();
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        if (!busy) EditFlyout.IsOpen = false;
    }
    #endregion

    #region إنشاء الباركود وطباعة القائمة والملصقات
    // يجهز رقمًا جديدًا للصنف الجاري إدخاله اعتمادًا على تسلسل الفرع الحالي.
    private async void GenerateOneBarcode_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage) return;
        await RunAsync(async () =>
        {
            AddBarcode.Text = await store.GetNextTypeBarcodeAsync();
            FieldFeedback.Clear(AddBarcode);
            AddBarcode.Focus();
            AddBarcode.SelectAll();
        }, "تعذر إنشاء باركود الصنف", MessageBoxImage.Error);
    }

    // يعرض تأكيدًا قبل استبدال باركود جميع الأنواع بتسلسل جديد، ثم يحدّث الجدول.
    private async void GenerateAllBarcodes_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage) return;
        if (UiMessages.Show(this, "إعادة إنشاء باركود الأنواع",
                "سيتم إنشاء باركود جديد لكل أنواع الأثاث في الموقع، بما فيها الأنواع التي لديها باركود حاليًا. هل تريد المتابعة؟",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        await RunAsync(async () =>
        {
            int count = await store.RegenerateTypeBarcodesAsync();
            await ReloadAsync();
            UiMessages.Show(this, "إنشاء باركود للأنواع", count == 0
                    ? "لا توجد أنواع أثاث في الموقع لإنشاء باركود لها."
                    : $"تم إعادة إنشاء باركود لـ {count:N0} نوعًا بالتسلسل.",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }, "تعذر إنشاء باركود الأنواع", MessageBoxImage.Error);
    }

    // يعيد الصفوف الظاهرة بعد فلتر الفئة حتى تطابق الطباعة ما يراه المستخدم.
    private List<FurnitureCatalogRow> GetVisibleRows() => LookupGrid.ItemsSource is IEnumerable<FurnitureCatalogRow> visible
        ? visible.ToList() : [];

    // يطبع الأنواع الظاهرة باستخدام قالب Furniture_list الأصلي من مجلد Reports.
    private void PrintList_Click(object sender, RoutedEventArgs e)
    {
        List<FurnitureCatalogRow> visible = GetVisibleRows();
        if (!CanManage || busy || visible.Count == 0)
        {
            if (visible.Count == 0) UiMessages.Show(this, "طباعة القائمة", "لا توجد أنواع ظاهرة للطباعة.",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShowPrintPreview(() => FurnitureTypePrintReport.CreateList(visible), "قائمة أنواع الأثاث");
    }

    // يحدد أو يلغي تحديد الأنواع الظاهرة في القائمة للطباعة الجماعية.
    private void SelectVisibleRows_Click(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not System.Windows.Controls.CheckBox checkBox) return;
        // يمنع الشبكة من اعتبار ضغط مربع الرأس أمر فرز أو تغيير صفها المحدد.
        e.Handled = true;
        bool select = checkBox.IsChecked == true;
        foreach (FurnitureCatalogRow row in GetVisibleRows()) row.IsSelected = select;
        LookupGrid.RefreshData();
    }

    // يحفظ اختيار مربع الصف مباشرة في سجل النوع لتبقى قائمة الطباعة مطابقة لما علّمه المستخدم.
    private void BarcodeRowSelection_Click(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not System.Windows.Controls.CheckBox checkBox ||
            checkBox.Tag is not FurnitureCatalogRow row) return;

        row.IsSelected = checkBox.IsChecked == true;
        e.Handled = true;
    }

    // يطبع باركود السطر الذي ضغط المستخدم على زر الطباعة الخاص به.
    private void PrintBarcodeRow_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage || GetCellRow<FurnitureCatalogRow>(sender) is not FurnitureCatalogRow row) return;
        PrintBarcodeRows([row]);
    }

    // يستخرج صف النوع من بيانات خلية DevExpress التي استضافت زر الطباعة.
    private static T? GetCellRow<T>(object? sender) where T : class
    {
        var context = (sender as FrameworkElement)?.DataContext;
        return context is EditGridCellData cell ? cell.RowData.Row as T : context as T;
    }

    // يطبع باركود جميع أنواع الموقع المحملة حتى لو كان الجدول يعرض فئة واحدة فقط.
    private void PrintAllBarcodes_Click(object sender, RoutedEventArgs e) => PrintBarcodeRows(rows);

    // يطبع الأنواع التي عليها علامة اختيار فقط، حتى إن كانت مخفية بفلتر الفئة الحالي.
    private void PrintSelectedBarcodes_Click(object sender, RoutedEventArgs e)
    {
        List<FurnitureCatalogRow> selectedRows = rows.Where(row => row.IsSelected).ToList();
        if (selectedRows.Count == 0)
        {
            UiMessages.Show(this, "طباعة الباركود المحدد", "علّم الأنواع المطلوب طباعتها في مربع الاختيار أولًا.",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PrintBarcodeRows(selectedRows);
    }

    // يجهز الملصقات ويرسلها مباشرة إلى الطابعة الافتراضية دون فتح معاينة.
    private void PrintBarcodeRows(IReadOnlyList<FurnitureCatalogRow> selectedRows)
    {
        if (busy || !CanManage) return;
        var barcodeRows = selectedRows.Where(row => !string.IsNullOrWhiteSpace(row.Barcode))
            .Select(row => new FurnitureBarcodeLabelRow(row.TypeCode.Trim(), row.Barcode.Trim())).ToList();
        if (barcodeRows.Count == 0)
        {
            UiMessages.Show(this, "طباعة الباركود", selectedRows.Count == 0
                    ? "حدد نوعًا واحدًا على الأقل أو أظهر أنواعًا للطباعة."
                    : "الأنواع المحددة لا تحتوي على أرقام باركود.",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            using XtraReport report = FurnitureTypePrintReport.CreateBarcodes(barcodeRows);
            report.ShowPrintStatusDialog = false;
            report.CreateDocument();
            report.Print();
        }
        catch (Exception ex)
        {
            UiMessages.Show(this, "تعذرت طباعة الباركود", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ينشئ صفحات التقرير قبل عرضها ويفصل الموارد السابقة عند تبديل قالب الطباعة.
    private void ShowPrintPreview(Func<XtraReport> createReport, string errorTitle)
    {
        XtraReport? report = null;
        try
        {
            report = createReport();
            report.CreateDocument();
            ReleasePrint();
            printReport = report;
            report = null;
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            report?.Dispose();
            ReleasePrint();
            UiMessages.Show(this, errorTitle, ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يفصل مستند التقرير عن العارض لتحرير موارد DevExpress عند إغلاق المعاينة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    #region الحذف وتنفيذ العمليات واختصارات النافذة
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        // سياق زر الحذف يشير إلى صفه حتى لو كان هناك صف آخر محدد.
        if ((sender as FrameworkElement)?.DataContext is EditGridCellData cell &&
            cell.RowData.Row is FurnitureCatalogRow row)
            await DeleteAsync(row);
    }

    private async Task DeleteAsync(FurnitureCatalogRow row)
    {
        if (busy || !CanManage || EditFlyout.IsOpen) return;
        await RunAsync(async () =>
        {
            // السجل المرتبط يعرض سبب المنع مباشرة قبل سؤال التأكيد.
            var reason = await store.GetTypeDeleteBlockReasonAsync(row.TypeId);
            if (reason is not null)
            {
                UiMessages.Show(this, "تعذر حذف البيان", reason, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!CanManage) return;
            if (UiMessages.Show(this, "حذف نوع الأثاث", $"هل تريد حذف «{row.Name}»؟",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            await store.DeleteTypeAsync(row.TypeId);
            await ReloadAsync();
        }, "تعذر حذف البيان", MessageBoxImage.Warning);
    }

    private async Task RunAsync(Func<Task> operation, string errorTitle, MessageBoxImage icon)
    {
        // لا يبدأ أمر آخر أو تُغلق النافذة بينما يعمل الحفظ أو التحميل.
        busy = true;
        AddButton.IsEnabled = false;
        GenerateAllButton.IsEnabled = false;
        try { await operation(); }
        catch (Exception ex) { UiMessages.Show(this, errorTitle, ex.Message, MessageBoxButton.OK, icon); }
        finally { busy = false; AddButton.IsEnabled = CanManage; GenerateAllButton.IsEnabled = CanManage; }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!busy) Close();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && PrintFlyout.IsOpen)
        {
            e.Handled = true;
            PrintFlyout.IsOpen = false;
        }
        else if (e.Key == Key.Escape && EditFlyout.IsOpen)
        {
            e.Handled = true;
            CancelEdit_Click(sender, e);
        }
        else if (e.Key == Key.Escape && !AddClass.IsDropDownOpen && !AddName.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            Close_Click(sender, e);
        }
        else if (e.Key == Key.Enter && AddName.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            Add_Click(sender, e);
        }
        else if (e.Key == Key.Enter && EditName.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            SaveEdit_Click(sender, e);
        }
        else if (e.Key == Key.F2 && LookupGrid.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            OpenSelectedEdit();
        }
        else if (e.Key == Key.Delete && LookupGrid.IsKeyboardFocusWithin && LookupGrid.SelectedItem is FurnitureCatalogRow row)
        {
            e.Handled = true;
            await DeleteAsync(row);
        }
    }
    #endregion
}
