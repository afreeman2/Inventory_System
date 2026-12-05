using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DevExpress.Data.Filtering;
using DevExpress.Xpf.Editors;
using DevExpress.Xpf.Editors.Helpers;
using DevExpress.Xpf.Grid;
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
using MahApps.Metro.IconPacks;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.Furniture;

public partial class FurnitureInventoryWindow : MetroWindow
{
    #region حالة النافذة والنطاق ومسودة الحصر
    private readonly Func<Cont_maintContext> contextFactory;
    private readonly FurnitureDataStore store;
    private readonly ServiceScope serviceScope;
    private readonly List<FurnitureLocationChoice> locations = [];
    private readonly List<T_Manage> managements = [];
    private readonly List<FurnitureTypeChoice> types = [];
    private readonly ObservableCollection<FurnitureDetailDraft> details = [];
    private XtraReport? printReport;
    private long? editingId;
    // يحمل مرجع السطر الذي فتحه المستخدم للتحرير بدل إنشاء صنف مكرر عند الحفظ.
    private FurnitureDetailDraft? editingDetail;
    private int sectionLoadVersion;
    // يحمي تحميل وحدات لوحة تعديل البند من نتائج استعلامات قديمة.
    private int detailEditSectionVersion;
    // يمنع طلب بحث أقدم من استبدال نتائج المقر الذي اختاره المستخدم لاحقًا.
    private int recordsLoadVersion;
    private bool loadingChoices;
    // يمنع حدث الإدارة من تحميل الوحدات مرتين عند فتح سطر موجود للتعديل.
    private bool loadingDetailLocation;
    // يمنع أحداث القائمة أثناء تعبئة لوحة تعديل السطر من تغيير اختيار الوحدة.
    private bool loadingDetailEdit;
    // يمنع تحديث خانة الباركود والصنف من استدعاء بعضهما أثناء المزامنة.
    private bool syncingBarcode;
    private bool busy;
    private bool closed;

    private bool CanManage => !closed && PremisesSection.User?.forfut == true && App.location is not null;
    private bool CanManageOrganizations => CanManage && PremisesSection.User?.mang_check == true;

    public FurnitureInventoryWindow() : this(OpenContext) { }

    internal FurnitureInventoryWindow(Func<Cont_maintContext> createContext)
    {
        contextFactory = createContext;
        var location = App.location ?? throw new InvalidOperationException("اختر موقع الدخول أولًا.");
        serviceScope = new ServiceScope(location.Branch_ID, location.Location_ID, location.Location);
        store = new FurnitureDataStore(contextFactory, serviceScope);
        InitializeComponent();
        DetailsGrid.ItemsSource = details;
        AddTypeButton.IsEnabled = CanManage;
        AddManagementButton.IsEnabled = AddSectionButton.IsEnabled = CanManageOrganizations;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Closed += (_, _) => { closed = true; ++sectionLoadVersion; ReleasePrint(); };
    }

    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options ?? throw new InvalidOperationException("إعداد الاتصال غير جاهز."));
    }
    #endregion

    #region تحميل القوائم وسجلات الحصر وتصفية التاريخ
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!CanManage)
        {
            UiMessages.Show(this, "صلاحية الأثاث", "لا تملك صلاحية فتح حصر الأثاث.", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }
        await ReloadChoicesAsync();
        RecordsGrid.ItemsSource = Array.Empty<FurnitureRecordRow>();
        PrintSearchButton.IsEnabled = false;
        StatusText.Text = "اختر المقر لعرض سجلات الحصر وبنودها.";
    }

    private async Task ReloadChoicesAsync()
    {
        loadingChoices = true;
        try
        {
            int? selectedBuildingId = FilterBuilding?.SelectedValue is int selectedId ? selectedId : null;
            locations.Clear(); locations.AddRange(await store.LoadLocationsAsync());
            managements.Clear(); managements.AddRange(await store.LoadManagementsAsync());
            types.Clear(); types.AddRange(await store.LoadTypesAsync());
            FilterBuilding!.ItemsSource = EditorBuilding.ItemsSource = locations;
            if (selectedBuildingId is int existingId && locations.Any(x => x.Id == existingId))
                FilterBuilding.SelectedValue = existingId;
            var managementChoices = managements
                .Select(x => new FurnitureLookupChoice(x.Manag_ID, x.Manag)).ToList();
            ManagementChoice.ItemsSource = EditManagementChoice.ItemsSource = managementChoices;
            TypeChoice.ItemsSource = types;
            EditTypeChoice.ItemsSource = types;
            SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
            AddTypeButton.IsEnabled = CanManage;
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل خيارات الأثاث", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loadingChoices = false; }
    }

    private async Task ReloadRecordsAsync()
    {
        if (!CanManage) return;
        int requestVersion = ++recordsLoadVersion;
        if (FilterBuilding.SelectedValue is not int buildingId)
        {
            RecordsGrid.ItemsSource = Array.Empty<FurnitureRecordRow>();
            PrintSearchButton.IsEnabled = false;
            RecordsGrid.SelectedItem = null;
            StatusText.Text = "اختر المقر لعرض سجلات الحصر وبنودها.";
            return;
        }
        RecordsGrid.ItemsSource = Array.Empty<FurnitureRecordRow>();
        PrintSearchButton.IsEnabled = false;
        RecordsGrid.SelectedItem = null;
        if (FromDate.SelectedDate is DateTime start && ToDate.SelectedDate is DateTime end && start.Date > end.Date)
        {
            FieldFeedback.Reject(FromDate, "تاريخ بداية البحث يجب أن يسبق تاريخ النهاية.");
            StatusText.Text = "تحقق من ترتيب تاريخ بداية البحث ونهايته.";
            return;
        }
        StatusText.Text = "جارٍ تحميل سجلات المقر المختار...";
        try
        {
            DateOnly? from = FromDate.SelectedDate is DateTime fromDate ? DateOnly.FromDateTime(fromDate) : null;
            DateOnly? to = ToDate.SelectedDate is DateTime toDate ? DateOnly.FromDateTime(toDate) : null;
            var records = await store.SearchAsync(buildingId, from, to);
            if (closed || requestVersion != recordsLoadVersion || FilterBuilding.SelectedValue is not int currentBuilding || currentBuilding != buildingId) return;
            RecordsGrid.ItemsSource = records;
            PrintSearchButton.IsEnabled = records.Any(record => record.Details.Count > 0);
            // تُفتح تفاصيل السجلات المحملة ليشاهد المستخدم أصنافها مجمعة من أول عرض.
            await Dispatcher.InvokeAsync(() =>
            {
                for (int index = 0; index < records.Count; index++)
                {
                    if (records[index].Details.Count == 0) continue;
                    int rowHandle = RecordsGrid.GetRowHandleByListIndex(index);
                    if (rowHandle >= 0) RecordsGrid.ExpandMasterRow(rowHandle);
                }
            }, DispatcherPriority.Loaded);
            if (closed || requestVersion != recordsLoadVersion) return;
            StatusText.Text = records.Count == 0
                ? "لا توجد سجلات حصر لهذا المقر ضمن التواريخ المحددة."
                : $"{records.Count:N0} سجل حصر • انقر مرتين على الرأس لفتحه وتعديله";
        }
        catch (Exception ex)
        {
            if (!closed && requestVersion == recordsLoadVersion) UiMessages.Show(this, "تعذر تحميل سجلات الحصر", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (FilterBuilding.SelectedValue is not int) FieldFeedback.Reject(FilterBuilding, "اختر المقر أولًا لعرض سجلات الحصر.");
        await ReloadRecordsAsync();
    }
    private async void FilterBuilding_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingChoices || FilterBuilding.SelectedValue is not int) { if (!loadingChoices) await ReloadRecordsAsync(); return; }
        FieldFeedback.Clear(FilterBuilding);
        await ReloadRecordsAsync();
    }
    private async void Management_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingChoices || loadingDetailLocation || SectionChoice is null) return;
        SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        SectionChoice.EditValue = null;
        if (ManagementChoice.EditValue is not short managerId) return;
        await LoadSectionsForManagementAsync(managerId);
    }

    // يحمّل وحدات الإدارة المختارة، ويتجاهل نتيجة الطلب إذا تغيّر الاختيار أثناء التحميل.
    private async Task LoadSectionsForManagementAsync(short managerId)
    {
        var version = ++sectionLoadVersion;
        try
        {
            var available = await store.LoadSectionsAsync(managerId);
            if (closed || version != sectionLoadVersion || ManagementChoice.EditValue is not short current || current != managerId) return;
            SectionChoice.ItemsSource = available
                .Select(x => new FurnitureLookupChoice(x.Secti_ID, x.Secti)).ToList();
        }
        catch (Exception ex) { if (!closed) UiMessages.Show(this, "تعذر تحميل الأقسام", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // يستبدل مرشح DevExpress بمقارنة الاسم المطبّع حتى تتطابق صور الألف والهمزة والياء والتاء المربوطة.
    private void ArabicLookup_SubstituteDisplayFilter(object sender, SubstituteDisplayFilterEventArgs e)
    {
        string normalized = ArabicGridSearch.Normalize(e.DisplayText);
        if (normalized.Length == 0) return;
        e.DisplayFilter = new FunctionOperator(FunctionOperatorType.StartsWith,
            new OperandProperty(nameof(FurnitureLookupChoice.SearchName)), new OperandValue(normalized));
        e.Handled = true;
    }

    // يوجّه البحث الموحّد إلى بيانات الرأس وبنود الأثاث بعد تطبيع اختلافات الحروف العربية.
    private void Records_SearchStringToFilterCriteria(object sender, SearchStringToFilterCriteriaEventArgs e) =>
        ArabicGridSearch.ApplyLookup(e, FunctionOperatorType.Contains, ("SearchContent", true));
    #endregion

    #region إنشاء مسودة الحصر وفتح سجل للتعديل
    private void NewRecord_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage) return;
        editingId = null;
        ClearEditor();
        EditorHeading.Text = "حصر أثاث جديد";
        if (FilterBuilding.SelectedValue is int buildingId) EditorBuilding.SelectedValue = buildingId;
        EditorDate.SelectedDate = DateTime.Today;
        EditorFlyout.IsOpen = true;
        EditorBuilding.Focus();
    }

    private async void Record_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (busy || !CanManage || RecordsGrid.SelectedItem is not FurnitureRecordRow selected) return;
        busy = true;
        try
        {
            var record = await store.LoadRecordAsync(selected.Id);
            if (record is null) { UiMessages.Show(this, "سجل الحصر", "لم يعد السجل موجودًا؛ حدّث القائمة.", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            editingId = record.Value.Header.Id;
            ClearEditor();
            EditorHeading.Text = "تعديل حصر الأثاث";
            EditorBuilding.SelectedValue = record.Value.Header.BuildingId;
            EditorDate.SelectedDate = record.Value.Header.Date?.ToDateTime(TimeOnly.MinValue);
            DescriptionInput.Text = record.Value.Header.Description;
            foreach (var row in record.Value.Details)
                details.Add(new FurnitureDetailDraft { Id = row.Id, TypeId = row.TypeId, ManagementId = row.ManagementId,
                    SectionId = row.SectionId, Type = row.Type, Management = row.Management, Section = row.Section,
                    Count = row.Count, Notes = row.Notes });
            EditorFlyout.IsOpen = true;
        }
        catch (Exception ex) { UiMessages.Show(this, "تعذر فتح سجل الحصر", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { busy = false; }
    }
    #endregion

    #region إضافة الأصناف إلى المسودة والبحث بالباركود
    // يضيف صنفًا جديدًا إلى المسودة؛ تعديل الصف له لوحة مستقلة تحفظ عند التأكيد فقط.
    private void AddDetail_Click(object sender, RoutedEventArgs e) => AddSelectedType(QuantityInput.EditValue);

    // يتحقق من المقر والإدارة والوحدة والصنف والكمية قبل إضافة السطر إلى المسودة.
    private void AddSelectedType(object? quantityValue)
    {
        FieldFeedback.Clear(EditorBuilding);
        if (EditorBuilding.SelectedValue is not int)
        { FieldFeedback.Reject(EditorBuilding, "اختر المقر قبل إضافة أصناف الحصر."); return; }
        FieldFeedback.Clear(ManagementChoice); FieldFeedback.Clear(SectionChoice);
        FieldFeedback.Clear(TypeChoice); FieldFeedback.Clear(QuantityInput);
        if (ManagementChoice.SelectedItem is not FurnitureLookupChoice manager)
        { FieldFeedback.Reject(ManagementChoice, "اختر الإدارة أولًا."); return; }
        if (SectionChoice.SelectedItem is not FurnitureLookupChoice section)
        { FieldFeedback.Reject(SectionChoice, "اختر القسم أو الوحدة."); return; }
        if (TypeChoice.SelectedItem is not FurnitureTypeChoice type)
        { FieldFeedback.Reject(TypeChoice, "اختر نوع الأثاث."); return; }
        if (!long.TryParse(Convert.ToString(quantityValue), out long quantity) || quantity <= 0)
        { FieldFeedback.Reject(QuantityInput, "أدخل كمية صحيحة أكبر من صفر."); return; }

        var existing = details.FirstOrDefault(x => x.TypeId == type.Id && x.ManagementId == manager.Id && x.SectionId == section.Id);
        if (existing is null)
        {
            details.Add(new FurnitureDetailDraft { TypeId = type.Id, ManagementId = manager.Id,
                SectionId = section.Id, Type = type.Name, Management = manager.Name,
                Section = section.Name, Count = quantity, Notes = NotesInput.Text?.Trim() ?? "" });
        }
        else
        {
            existing.Count += quantity;
            if (!string.IsNullOrWhiteSpace(NotesInput.Text)) existing.Notes = NotesInput.Text.Trim();
        }
        ResetDetailEntry();
    }

    // يطابق النص المدخل بالباركود ويختار الصنف فور تطابقه، دون مسح النص أثناء الكتابة.
    private void BarcodeInput_Changed(object sender, EditValueChangedEventArgs e)
    {
        if (syncingBarcode) return;
        string barcode = BarcodeInput.Text?.Trim() ?? "";
        var type = types.FirstOrDefault(x => !string.IsNullOrWhiteSpace(barcode)
            && string.Equals(x.Barcode?.Trim(), barcode, StringComparison.OrdinalIgnoreCase));
        if (type is not null) FieldFeedback.Clear(BarcodeInput);
        syncingBarcode = true;
        try { TypeChoice.EditValue = type?.Id; }
        finally { syncingBarcode = false; }
    }

    // يعرض باركود الصنف فور اختياره من القائمة.
    private void TypeChoice_Changed(object sender, RoutedEventArgs e)
    {
        if (syncingBarcode) return;
        syncingBarcode = true;
        try { BarcodeInput.EditValue = (TypeChoice.SelectedItem as FurnitureTypeChoice)?.Barcode ?? ""; }
        finally { syncingBarcode = false; }
        FieldFeedback.Clear(TypeChoice);
        FieldFeedback.Clear(BarcodeInput);
    }

    private void Barcode_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var barcode = BarcodeInput.Text?.Trim();
        var type = types.FirstOrDefault(x => !string.IsNullOrWhiteSpace(barcode)
            && string.Equals(x.Barcode?.Trim(), barcode, StringComparison.OrdinalIgnoreCase));
        if (type is null) { FieldFeedback.Reject(BarcodeInput, "لم يُعثر على نوع أثاث بهذا الباركود."); return; }
        TypeChoice.EditValue = type.Id;
        QuantityInput.EditValue = 1;
        AddSelectedType(1L);
    }

    // يحمّل السطر المحدد إلى لوحة مستقلة حتى لا تتغير بيانات القائمة قبل الحفظ.
    private async void DetailsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DetailsGrid.SelectedItem is not FurnitureDetailDraft row || busy) return;
        editingDetail = row;
        loadingDetailEdit = true;
        try
        {
            EditManagementChoice.EditValue = row.ManagementId;
            EditSectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
            EditSectionChoice.EditValue = null;
            EditTypeChoice.EditValue = row.TypeId;
            EditBarcodeInput.EditValue = types.FirstOrDefault(x => x.Id == row.TypeId)?.Barcode ?? "";
            EditQuantityInput.EditValue = row.Count;
            EditNotesInput.EditValue = row.Notes;
        }
        finally { loadingDetailEdit = false; }

        await LoadDetailEditSectionsAsync(row.ManagementId);
        if (!ReferenceEquals(editingDetail, row)) return;
        EditSectionChoice.EditValue = row.SectionId;
        DetailEditFlyout.IsOpen = true;
        EditManagementChoice.Focus();
    }

    // يعيد حقول الإضافة إلى حالتها الأولية بعد إضافة بند جديد.
    private void ResetDetailEntry()
    {
        QuantityInput.EditValue = 1;
        NotesInput.Clear();
        BarcodeInput.Clear();
        TypeChoice.EditValue = null;
        TypeChoice.Focus();
    }

    // يغلق لوحة التعديل دون تطبيق أي تغيير على السطر الأصلي.
    private void CancelDetailEdit_Click(object sender, RoutedEventArgs e)
    {
        DetailEditFlyout.IsOpen = false;
    }

    #region تحرير بند الحصر من نافذة التفاصيل
    // يحدّث قائمة أقسام لوحة التعديل عند تغيير الإدارة.
    private async void EditManagement_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingDetailEdit) return;
        EditSectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        EditSectionChoice.EditValue = null;
        if (EditManagementChoice.EditValue is short managementId)
            await LoadDetailEditSectionsAsync(managementId);
    }

    // يجلب أقسام الإدارة المختارة ويتجاهل نتائج الإدارة السابقة عند سرعة التبديل.
    private async Task LoadDetailEditSectionsAsync(short managementId)
    {
        int version = ++detailEditSectionVersion;
        try
        {
            var sections = await store.LoadSectionsAsync(managementId);
            if (closed || version != detailEditSectionVersion || !DetailEditFlyout.IsOpen && editingDetail is null
                || EditManagementChoice.EditValue is not short currentId || currentId != managementId) return;
            EditSectionChoice.ItemsSource = sections.Select(x => new FurnitureLookupChoice(x.Secti_ID, x.Secti)).ToList();
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر تحميل الأقسام", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يعبّئ الباركود عند اختيار الصنف داخل لوحة التعديل.
    private void EditType_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingDetailEdit || syncingBarcode) return;
        syncingBarcode = true;
        try { EditBarcodeInput.EditValue = (EditTypeChoice.SelectedItem as FurnitureTypeChoice)?.Barcode ?? ""; }
        finally { syncingBarcode = false; }
        FieldFeedback.Clear(EditTypeChoice);
        FieldFeedback.Clear(EditBarcodeInput);
    }

    // يختار الصنف تلقائيًا عند إدخال باركوده في لوحة التعديل.
    private void EditBarcode_Changed(object sender, EditValueChangedEventArgs e)
    {
        if (loadingDetailEdit || syncingBarcode) return;
        string barcode = EditBarcodeInput.Text?.Trim() ?? "";
        var type = types.FirstOrDefault(x => !string.IsNullOrWhiteSpace(barcode)
            && string.Equals(x.Barcode?.Trim(), barcode, StringComparison.OrdinalIgnoreCase));
        syncingBarcode = true;
        try { EditTypeChoice.EditValue = type?.Id; }
        finally { syncingBarcode = false; }
        if (type is not null) FieldFeedback.Clear(EditBarcodeInput);
    }

    // يثبت تطابق الباركود عند الضغط على Enter داخل لوحة تعديل البند.
    private void EditBarcode_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var type = types.FirstOrDefault(x => string.Equals(x.Barcode?.Trim(), EditBarcodeInput.Text?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null) { FieldFeedback.Reject(EditBarcodeInput, "لم يُعثر على نوع أثاث بهذا الباركود."); return; }
        EditTypeChoice.EditValue = type.Id;
        EditQuantityInput.Focus();
    }

    // يتحقق من مدخلات اللوحة ثم يحدّث مسودة السطر عند الضغط على حفظ التعديل.
    private void SaveDetailEdit_Click(object sender, RoutedEventArgs e)
    {
        if (editingDetail is not FurnitureDetailDraft row) return;
        FieldFeedback.Clear(EditManagementChoice); FieldFeedback.Clear(EditSectionChoice);
        FieldFeedback.Clear(EditTypeChoice); FieldFeedback.Clear(EditQuantityInput);
        if (EditManagementChoice.SelectedItem is not FurnitureLookupChoice management)
        { FieldFeedback.Reject(EditManagementChoice, "اختر الإدارة."); return; }
        if (EditSectionChoice.SelectedItem is not FurnitureLookupChoice section)
        { FieldFeedback.Reject(EditSectionChoice, "اختر القسم أو الوحدة."); return; }
        if (EditTypeChoice.SelectedItem is not FurnitureTypeChoice type)
        { FieldFeedback.Reject(EditTypeChoice, "اختر نوع الأثاث."); return; }
        if (!long.TryParse(Convert.ToString(EditQuantityInput.EditValue), out long quantity) || quantity <= 0)
        { FieldFeedback.Reject(EditQuantityInput, "أدخل كمية صحيحة أكبر من صفر."); return; }

        // لا تُمس القيم الأصلية إلا بعد اجتياز التحقق واختيار المستخدم للحفظ.
        row.ManagementId = management.Id;
        row.Management = management.Name;
        row.SectionId = section.Id;
        row.Section = section.Name;
        row.TypeId = type.Id;
        row.Type = type.Name;
        row.Count = quantity;
        row.Notes = EditNotesInput.Text?.Trim() ?? "";
        DetailEditFlyout.IsOpen = false;
    }

    // عند الإغلاق يمسح المسودة المؤقتة ويمنع بقاء نتائج تحميل قديمة.
    private void DetailEditFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (DetailEditFlyout.IsOpen) return;
        ++detailEditSectionVersion;
        editingDetail = null;
        ClearDetailEditFields();
    }

    // يفرغ حقول لوحة التعديل وأخطاء التحقق بعد الحفظ أو الإلغاء.
    private void ClearDetailEditFields()
    {
        loadingDetailEdit = true;
        try
        {
            EditManagementChoice.EditValue = null;
            EditSectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
            EditSectionChoice.EditValue = null;
            EditTypeChoice.EditValue = null;
            EditBarcodeInput.Clear();
            EditQuantityInput.EditValue = 1;
            EditNotesInput.Clear();
        }
        finally { loadingDetailEdit = false; }
        FieldFeedback.Clear(EditManagementChoice); FieldFeedback.Clear(EditSectionChoice);
        FieldFeedback.Clear(EditTypeChoice); FieldFeedback.Clear(EditBarcodeInput);
        FieldFeedback.Clear(EditQuantityInput); FieldFeedback.Clear(EditNotesInput);
    }
    #endregion

    private void RemoveDetail_Click(object sender, RoutedEventArgs e)
    {
        if (GetCellRow<FurnitureDetailDraft>(sender) is not FurnitureDetailDraft row) return;
        if (UiMessages.Show(this, "حذف صنف من الحصر", $"هل تريد حذف الصنف «{row.Type}» من قائمة الحصر؟",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (ReferenceEquals(editingDetail, row)) DetailEditFlyout.IsOpen = false;
        details.Remove(row);
    }

    private async void AddType_Click(object sender, RoutedEventArgs e)
    {
        if (!CanManage || busy) return;
        // زر الإضافة من الحصر يفتح نفس نافذة أنواع الأثاث الموجودة في البيانات المساعدة.
        new FurnitureTypeWindow { Owner = this }.ShowDialog();
        types.Clear(); types.AddRange(await store.LoadTypesAsync());
        TypeChoice.ItemsSource = EditTypeChoice.ItemsSource = types;
    }
    #endregion

    #region فتح نافذة إضافة الإدارة أو القسم وتحديث الاختيارات
    private async void AddManagement_Click(object sender, RoutedEventArgs e) => await OpenOrganizationLookupAsync(false);
    private async void AddSection_Click(object sender, RoutedEventArgs e) => await OpenOrganizationLookupAsync(true);

    // يفتح شاشة الإدارات والأقسام المعتمدة ثم يحدّث خانات الحصر ويحافظ على اختيارات المستخدم.
    private async Task OpenOrganizationLookupAsync(bool sections)
    {
        if (busy || !CanManage) return;
        if (!CanManageOrganizations)
        {
            UiMessages.Show(this, "صلاحية الإدارات والأقسام", "لا تملك صلاحية إضافة الإدارات أو الأقسام.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        short? selectedManagement = ManagementChoice.EditValue is short managementId ? managementId : null;
        short? selectedSection = SectionChoice.EditValue is short sectionId ? sectionId : null;
        var existingManagementIds = managements.Select(x => x.Manag_ID).ToHashSet();
        var existingSectionIds = SectionChoice.Items.OfType<FurnitureLookupChoice>().Select(x => x.Id).ToHashSet();

        new OrganizationLookupWindow(serviceScope, sections, selectedManagement) { Owner = this }.ShowDialog();
        await ReloadChoicesAsync();

        // نختار الإدارة أو القسم الجديد عند عدم وجود اختيار سابق، وإلا نحافظ على اختيار المستخدم.
        if (!sections && selectedManagement is null)
            selectedManagement = managements.FirstOrDefault(x => !existingManagementIds.Contains(x.Manag_ID))?.Manag_ID;

        SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        SectionChoice.EditValue = null;
        loadingDetailLocation = true;
        try { ManagementChoice.EditValue = selectedManagement; }
        finally { loadingDetailLocation = false; }

        if (selectedManagement is short selectedManagementId)
        {
            await LoadSectionsForManagementAsync(selectedManagementId);
            if (sections && selectedSection is null)
                selectedSection = SectionChoice.Items.OfType<FurnitureLookupChoice>()
                    .FirstOrDefault(x => !existingSectionIds.Contains(x.Id))?.Id;
            SectionChoice.EditValue = selectedSection;
        }
        else ManagementChoice.EditValue = null;
    }
    #endregion

    #region حفظ سجل الحصر والتحقق من مدخلاته
    private async void SaveEditor_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage) return;
        FieldFeedback.Clear(EditorBuilding); FieldFeedback.Clear(EditorDate); FieldFeedback.Clear(DescriptionInput);
        if (EditorBuilding.SelectedValue is not int buildingId) { FieldFeedback.Reject(EditorBuilding, "اختر المقر."); return; }
        if (EditorDate.SelectedDate is not DateTime date) { FieldFeedback.Reject(EditorDate, "اختر تاريخ الحصر."); return; }
        if (string.IsNullOrWhiteSpace(DescriptionInput.Text)) { FieldFeedback.Reject(DescriptionInput, "أدخل بيان الحصر."); return; }
        if (details.Count == 0) { UiMessages.Show(this, "بيان الحصر", "أضف صنفًا واحدًا على الأقل قبل الحفظ.", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        busy = true; SaveButton.IsEnabled = false;
        try
        {
            var draft = new FurnitureRecordDraft(editingId, buildingId, DateOnly.FromDateTime(date), DescriptionInput.Text,
                details.ToArray());
            await store.SaveRecordAsync(draft);
            EditorFlyout.IsOpen = false;
            await ReloadRecordsAsync();
            StatusText.Text = "تم حفظ سجل الحصر وبنوده.";
        }
        catch (Exception ex) { UiMessages.Show(this, "تعذر حفظ الحصر", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { busy = false; SaveButton.IsEnabled = true; }
    }

    #region طباعة كشف الأثاث بالقالب المعتمد
    // يطبع كل سجلات الحصر المعروضة بعد تطبيق بحث المقر والتاريخ.
    private void PrintSearchResults_Click(object sender, RoutedEventArgs e)
    {
        if (!CanManage || busy) return;
        List<FurnitureRecordRow> records = RecordsGrid.ItemsSource is IEnumerable<FurnitureRecordRow> source
            ? source.ToList() : [];
        if (records.Count == 0)
        {
            UiMessages.Show(this, "نموذج الحصر", "نفّذ البحث أولًا، ولا توجد سجلات حصر معروضة للطباعة.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var organization = T_Inventory_Location.GetOrganizationNames(serviceScope.BranchId);
            var heads = T_Inventory_Location.GetOrganizationNamesuser(serviceScope.BranchId);
            List<FurnitureReportRow> rows = records.SelectMany(record => record.Details.Select(detail =>
                new FurnitureReportRow(record.Id, record.DateText, record.Building, record.Description,
                    detail.Management, detail.Section, detail.Type, detail.Count, detail.Notes)
                {
                    BuildingId = record.BuildingId,
                    BranchId = serviceScope.BranchId,
                    BranchName = App.Branch_Name ?? string.Empty,
                    TypeId = detail.TypeId,
                    ManagementId = detail.ManagementId,
                    SectionId = detail.SectionId,
                    DepartmentName = organization.Department,
                    UnitName = organization.Unit,
                    DepartmentHead = heads.depuser,
                    UnitHead = heads.Unituser
                })).ToList();
            if (rows.Count == 0)
            {
                UiMessages.Show(this, "نموذج الحصر", "السجلات المعروضة لا تحتوي على بنود للطباعة.",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ReleasePrint();
            printReport = FurnitureInventoryReport.Create("Furniture_Report.repx", rows);
            // يجهز صفحات القالب ثم يفتح المعاينة دون تغيير نتائج البحث.
            printReport.CreateDocument();
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            ReleasePrint();
            UiMessages.Show(this, "تعذر طباعة كشوف الحصر", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يحمّل تفاصيل الرأس المختار ويحولها إلى صفوف القالب الأصلي دون فتح اتصال من داخل التقرير.
    private async void PrintRecord_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage || GetCellRow<FurnitureRecordRow>(sender) is not FurnitureRecordRow row) return;
        busy = true;
        try
        {
            var record = await store.LoadRecordAsync(row.Id);
            if (closed) return;
            if (record is null)
            {
                UiMessages.Show(this, "تعذر طباعة كشف الأثاث", "لم يعد سجل الحصر متاحًا ضمن موقع الدخول.",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var organization = T_Inventory_Location.GetOrganizationNames(serviceScope.BranchId);
            var heads = T_Inventory_Location.GetOrganizationNamesuser(serviceScope.BranchId);
            List<FurnitureReportRow> rows = record.Value.Details.Select(detail =>
                new FurnitureReportRow(record.Value.Header.Id, record.Value.Header.DateText,
                    record.Value.Header.Building, record.Value.Header.Description, detail.Management,
                    detail.Section, detail.Type, detail.Count, detail.Notes)
                {
                    BuildingId = record.Value.Header.BuildingId,
                    BranchId = serviceScope.BranchId,
                    BranchName = App.Branch_Name ?? string.Empty,
                    TypeId = detail.TypeId,
                    ManagementId = detail.ManagementId,
                    SectionId = detail.SectionId,
                    DepartmentName = organization.Department,
                    UnitName = organization.Unit,
                    DepartmentHead = heads.depuser,
                    UnitHead = heads.Unituser
                }).ToList();

            ReleasePrint();
            printReport = FurnitureInventoryReport.Create("Furniture_Report.repx", rows);
            // ينشئ صفحات المستند قبل إسناده إلى عارض WPF حتى لا تظهر لوحة معاينة فارغة.
            printReport.CreateDocument();
            PrintPreview.DocumentSource = printReport;
            PrintFlyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            if (!closed) UiMessages.Show(this, "تعذر إنشاء معاينة كشف الأثاث", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { busy = false; }
    }

    // يفصل القالب عن العارض لتحرير موارده عند إغلاق لوحة المعاينة.
    private void PrintFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (!PrintFlyout.IsOpen) ReleasePrint();
    }

    private void ClosePrint_Click(object sender, RoutedEventArgs e) => PrintFlyout.IsOpen = false;

    // يتخلص من التقرير السابق قبل معاينة سجل جديد أو إنهاء النافذة.
    private void ReleasePrint()
    {
        if (PrintPreview is not null) PrintPreview.DocumentSource = null;
        printReport?.Dispose();
        printReport = null;
    }
    #endregion

    private async void DeleteRecord_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !CanManage || GetCellRow<FurnitureRecordRow>(sender) is not FurnitureRecordRow row) return;
        if (UiMessages.Show(this, "حذف حصر الأثاث", $"هل تريد حذف الحصر رقم {row.Id} وبنوده؟",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        busy = true;
        try { await store.DeleteRecordAsync(row.Id); await ReloadRecordsAsync(); }
        catch (Exception ex) { UiMessages.Show(this, "تعذر حذف الحصر", ex.Message, MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { busy = false; }
    }
    #endregion

    #region قراءة سجل الصف من سياق خلية DevExpress
    // سياق قالب الخلية هو بيانات الخلية؛ نقرأ الصف الفعلي مع دعم الاستدعاء المباشر أيضًا.
    private static T? GetCellRow<T>(object? sender) where T : class
    {
        var dataContext = (sender as FrameworkElement)?.DataContext;
        return dataContext is EditGridCellData cell ? cell.RowData.Row as T : dataContext as T;
    }
    #endregion

    #region تصفية أعمدة تفاصيل الحصر من شريط رؤوس القروب
    // لأن العناوين أصبحت ضمن صف المجموعة، نصل إلى الجدول المالك لفتح محرر التصفية المعتاد للعمود.
    private void GroupColumnFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not GridColumn column) return;

        DependencyObject? parent = element;
        while (parent is not null && parent is not GridControl)
            parent = VisualTreeHelper.GetParent(parent);

        if (parent is GridControl grid && grid.View is TableView view)
            view.ShowFilterEditor(column);
    }
    #endregion

    #region إغلاق اللوحة ومسح المسودة والنافذة
    private void EditorFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (EditorFlyout.IsOpen) return;
        editingId = null;
        ClearEditor();
    }

    private void ClearEditor()
    {
        DetailEditFlyout.IsOpen = false;
        details.Clear();
        editingDetail = null;
        EditorBuilding.SelectedItem = null; EditorDate.SelectedDate = null; DescriptionInput.Clear();
        ManagementChoice.EditValue = null; SectionChoice.ItemsSource = Array.Empty<FurnitureLookupChoice>();
        TypeChoice.EditValue = null; QuantityInput.EditValue = 1; NotesInput.Clear(); BarcodeInput.Clear();
        ClearEditorErrors();
    }

    private void ClearEditorErrors()
    {
        FieldFeedback.Clear(EditorBuilding); FieldFeedback.Clear(EditorDate); FieldFeedback.Clear(DescriptionInput);
        FieldFeedback.Clear(ManagementChoice); FieldFeedback.Clear(SectionChoice); FieldFeedback.Clear(TypeChoice);
        FieldFeedback.Clear(QuantityInput); FieldFeedback.Clear(NotesInput); FieldFeedback.Clear(BarcodeInput);
    }

    private void CancelEditor_Click(object sender, RoutedEventArgs e) => EditorFlyout.IsOpen = false;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && PrintFlyout.IsOpen) { PrintFlyout.IsOpen = false; e.Handled = true; return; }
        if (e.Key == Key.Escape && EditorFlyout.IsOpen) { EditorFlyout.IsOpen = false; e.Handled = true; }
    }
    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (busy) e.Cancel = true;
        else
        {
            closed = true;
            ++sectionLoadVersion;
            ++detailEditSectionVersion;
            EditorFlyout.IsOpen = false;
            DetailEditFlyout.IsOpen = false;
            PrintFlyout.IsOpen = false;
            ReleasePrint();
        }
    }
    #endregion
}
