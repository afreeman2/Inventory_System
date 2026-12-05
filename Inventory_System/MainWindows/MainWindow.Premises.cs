using Inventory_System.Dashboard;
using Inventory_System.Inventory_Windows.owned_Windows;
using Inventory_System.Inventory_Windows.leased_Windows;
using Inventory_System.Premises;
using Inventory_System.Archive;
using Inventory_System.Furniture;
using Inventory_System.support_Data;
using MahApps.Metro.IconPacks;
using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.MainWindows;

public partial class MainWindow
{
    #region قوائم الحصر والوصول السريع
    private PremisesData premisesData = null!;
    private PremisesKind selectedKind;
    // يحدد إن كانت لوحة الأقسام مفتوحة لاستعراض التقارير للقراءة فقط.
    private bool premisesReportSelection;

    private sealed record WorkspaceAction(string Section, string Title, string Description, string Shortcut,
        PackIconMaterialKind Icon, Func<bool> CanOpen, Action Open, bool BranchReportOnly = false)
    {
        public bool IsEnabled => CanOpen();
    }

    private sealed record PremisesCard(PremisesSection Section, bool IsEnabled, string Description)
    {
        public string Title => Section.Title;
        public PackIconMaterialKind Icon => Section.Icon;
    }

    private WorkspaceAction[] workspaceActions = [];

    private void InitializeWorkspace()
    {
        // يتيح بند القائمة القديم نفس شاشة تقارير الفروع مع تطبيق الصلاحية المستقلة.
        BranchReportsMenu.Visibility = CanViewBranchReports() ? Visibility.Visible : Visibility.Collapsed;
        BranchReportsMenu.IsEnabled = CanViewBranchReports();
        var locations = PremisesSection.All[0];
        // نربط زر المستفيدين واختصاره القديم بنفس الإجراء والصلاحية.
        var beneficiaries = new WorkspaceAction("reference", "المستفيدون من المقرات",
            "فتح بيانات المستفيدين من المقرات.", "Alt+P", PackIconMaterialKind.AccountGroupOutline,
            CanManageBeneficiaries, OpenBeneficiaries);
        // تستخدم القوائم والوصول السريع والاختصارات الإجراءات نفسها وصلاحيات الحساب المسجّل.
        workspaceActions =
        [
            new("operations", "حصر المقرات المملوكة", "فتح أقسام حصر المقرات بحسب نوع الحصر.", "Ctrl+D",
                PackIconMaterialKind.OfficeBuildingOutline, () => CanOpenPremises(PremisesKind.Owned), () => OpenPremises(PremisesKind.Owned)),
            new("operations", "حصر المقرات المؤجرة", "فتح أقسام حصر المقرات المؤجرة.", "Ctrl+C",
                PackIconMaterialKind.KeyOutline, () => CanOpenPremises(PremisesKind.Rented), () => OpenPremises(PremisesKind.Rented)),
            // صلاحية forfut القديمة تفتح حصر الأثاث وسجلات أنواعه وفئاته في موقع الدخول.
            new("operations", "حصر الأثاث", "إضافة سجلات الحصر وبنود الأثاث والبحث فيها.", "Ctrl+Shift+F",
                PackIconMaterialKind.ClipboardListOutline, CanManageFurniture, OpenFurnitureInventory),
            new("reference", "بيانات المقرات المملوكة", "إضافة وتعديل أسماء المقرات المملوكة وعناوينها.", "Ctrl+F",
                PackIconMaterialKind.OfficeBuildingOutline, () => locations.CanOpen(PremisesKind.Owned),
                () => OpenRegister(PremisesKind.Owned, locations)),
            new("reference", "بيانات المقرات المؤجرة", "إضافة وتعديل أسماء المقرات المؤجرة وعناوينها.", "Ctrl+G",
                PackIconMaterialKind.KeyOutline, () => locations.CanOpen(PremisesKind.Rented),
                () => OpenRegister(PremisesKind.Rented, locations)),
            // تفتح البيانات المساعدة نفس واجهتي العقود، بصلاحيات المصدر ونطاق موقع تسجيل الدخول.
            new("reference", "شركات الخدمات", "إضافة وتعديل شركات الخدمات في الفرع والموقع الحاليين.", "Alt+U",
                PackIconMaterialKind.OfficeBuildingPlusOutline, () => CanManageServiceLookup(false), () => OpenServiceLookup(false)),
            new("reference", "أنواع التعاقد", "إضافة وتعديل أنواع عقود شركات الخدمات.", "Alt+V",
                PackIconMaterialKind.FormatListBulletedType, () => CanManageServiceLookup(true), () => OpenServiceLookup(true)),
            beneficiaries,
            // قوائم التأمين مستقلة عن شركات الخدمات وتتبع صلاحيات التأمين وموقع الدخول.
            new("reference", "شركات التأمين", "إضافة وتعديل شركات التأمين في الفرع والموقع الحاليين.", "Ctrl+Shift+I",
                PackIconMaterialKind.ShieldCheckOutline, () => CanManageInsuranceLookup(false), () => OpenInsuranceLookup(false)),
            new("reference", "أنواع التأمين", "إضافة وتعديل أنواع التأمين في الفرع والموقع الحاليين.", "Ctrl+Shift+T",
                PackIconMaterialKind.FormatListBulletedType, () => CanManageInsuranceLookup(true), () => OpenInsuranceLookup(true)),
            // نفس صلاحية الإدارات في المصدر القديم للواجهتين المساعدتين.
            new("reference", "الإدارات والأقسام", "إضافة وتعديل الإدارات والأقسام في موقع الدخول.", "Ctrl+Shift+M",
                PackIconMaterialKind.Domain, CanManageOrganizations, () => OpenOrganizations(false)),
            new("reference", "الأقسام أو الوحدات", "إضافة وتعديل الوحدات التابعة لكل إدارة أو قسم.", "Ctrl+Shift+N",
                PackIconMaterialKind.FileTree, CanManageOrganizations, () => OpenOrganizations(true)),
            new("reference", "أنواع الأثاث", "إضافة وتعديل أنواع الأثاث وباركوداتها وفئاتها.", "Ctrl+Shift+Y",
                PackIconMaterialKind.ShapeOutline, CanManageFurniture, () => OpenFurnitureCatalog(true)),
            new("reference", "فئات الأثاث", "إضافة وتعديل فئات الأثاث ونسب استهلاكها.", "Ctrl+Shift+K",
                PackIconMaterialKind.FormatListBulleted, CanManageFurniture, () => OpenFurnitureCatalog(false)),
            new("reports", "تقارير حصر العقارات المملوكة", "اختر تقريرًا لسجلات العقارات المملوكة أو استعرض قائمة المقرات.", "Ctrl+Alt+1",
                PackIconMaterialKind.FileChartOutline, () => PremisesSection.CanReport(PremisesKind.Owned), () => OpenPremisesReports(PremisesKind.Owned)),
            new("reports", "تقارير حصر العقارات المؤجرة", "اختر تقريرًا لسجلات المباني المؤجرة بنفس قوالب تقارير المملوكة.", "Ctrl+Alt+2",
                PackIconMaterialKind.FileChartOutline, () => PremisesSection.CanReport(PremisesKind.Rented), () => OpenPremisesReports(PremisesKind.Rented)),
            new("reports", "إحصائية المقرات", "جمع مصروفات وديون المقرات خلال فترة تختارها.", "Ctrl+Alt+3",
                PackIconMaterialKind.ChartBoxOutline, CanViewPremisesStatistics, OpenPremisesStatistics),
            new("reports", "تقارير الأثاث", "استعراض وطباعة بنود حصر الأثاث حسب المقر والتاريخ والإدارة والصنف.", "Ctrl+Alt+5",
                PackIconMaterialKind.FileChartOutline, CanManageFurniture, OpenFurnitureReports),
            new("reports", "تقارير العقارات المملوكة للفروع", "تقارير المباني المملوكة موزعة على الفروع مع التصفية داخل الواجهة.", "Ctrl+Alt+6",
                PackIconMaterialKind.Domain, CanViewBranchReports, () => OpenBranchReports(PremisesKind.Owned), true),
            new("reports", "تقارير العقارات المؤجرة للفروع", "تقارير المباني المؤجرة موزعة على الفروع مع التصفية داخل الواجهة.", "Ctrl+Alt+7",
                PackIconMaterialKind.Domain, CanViewBranchReports, () => OpenBranchReports(PremisesKind.Rented), true),
            new("reports", "إحصائيات عمل الفروع", "عدد الفواتير وعقود الخدمات والتأمين وكشوف الأثاث لكل فرع حسب السنة.", "Ctrl+Alt+4",
                PackIconMaterialKind.ChartBoxOutline, CanViewBranchReports, OpenBranchWorkStatistics, true),
            new("reports", "تقارير حصر الأثاث للفروع", "استعراض كشوف حصر الأثاث حسب الفرع والتاريخ.", "Ctrl+Alt+8",
                PackIconMaterialKind.ClipboardListOutline, CanViewBranchReports, OpenBranchFurnitureReports, true),
            new("settings", "إغلاق المنظومة", "إنهاء العمل وإغلاق المنظومة.", "Alt+F4",
                PackIconMaterialKind.Logout, () => true, Close),
            new("settings", "المستخدمون والصلاحيات", "إضافة الحسابات النشطة وضبط صلاحيات المقرات.", "F10",
                PackIconMaterialKind.AccountGroupOutline, CanManageUserAccounts, OpenUsersWindow),
            // يتيح تعديل تسمية الموقع للحساب المخول بإدارة المواقع ضمن الفرع الحالي.
            new("settings", "بيانات الموقع", "عرض الموقع الحالي وتعديل تسميته مع إبقاء سجلاته.", "",
                PackIconMaterialKind.MapMarkerOutline, CanManageLocationName, OpenLocationSettings),
            // قصر سجلات المراقبة على صلاحية إدارة المستخدمين لحماية بيانات التدقيق.
            new("settings", "مراقب المنظومة", "استعراض عمليات الإضافة والتعديل والحذف في المنظومة.", "Ctrl+Alt+O",
                PackIconMaterialKind.ClipboardTextClockOutline, CanViewObservers, OpenObserverMonitor),
            new("settings", "مراقب التطبيق", "استعراض سجل العمليات الواردة من تطبيق Android.", "Ctrl+Alt+A",
                PackIconMaterialKind.CellphoneInformation, CanViewObservers, OpenAppMonitor),
            new("settings", "تغيير كلمة المرور", "تحديث كلمة مرور المستخدم المسجّل.", "F11",
                PackIconMaterialKind.LockReset, CanChangeOwnPassword, OpenPasswordChangeWindow),
            new("help", "حول المنظومة", "التعريف بمنظومة حصر المقرات.", "F1",
                PackIconMaterialKind.InformationOutline, () => true, ShowPremisesAbout)
        ];
        RegisterPremisesShortcut(workspaceActions[0], Key.D);
        RegisterPremisesShortcut(workspaceActions[1], Key.C);
        RegisterPremisesShortcut(workspaceActions[2], Key.F);
        RegisterPremisesShortcut(workspaceActions[3], Key.G);
        RegisterPremisesShortcut(workspaceActions[4], Key.U, ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions[5], Key.V, ModifierKeys.Alt);
        // تربط الاختصارات الإضافية بكل بطاقة حتى تمر عبر فحص صلاحية الواجهة نفسها.
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "حصر الأثاث"), Key.F, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "شركات التأمين"), Key.I, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "أنواع التأمين"), Key.T, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "الإدارات والأقسام"), Key.M, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "الأقسام أو الوحدات"), Key.N, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "أنواع الأثاث"), Key.Y, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "فئات الأثاث"), Key.K, ModifierKeys.Control | ModifierKeys.Shift);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "مراقب المنظومة"), Key.O, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "مراقب التطبيق"), Key.A, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير حصر العقارات المملوكة"), Key.D1, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير حصر العقارات المؤجرة"), Key.D2, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "إحصائية المقرات"), Key.D3, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير الأثاث"), Key.D5, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير العقارات المملوكة للفروع"), Key.D6, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير العقارات المؤجرة للفروع"), Key.D7, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "إحصائيات عمل الفروع"), Key.D4, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تقارير حصر الأثاث للفروع"), Key.D8, ModifierKeys.Control | ModifierKeys.Alt);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "المستخدمون والصلاحيات"), Key.F10, ModifierKeys.None);
        RegisterPremisesShortcut(workspaceActions.First(action => action.Title == "تغيير كلمة المرور"), Key.F11, ModifierKeys.None);
        RegisterPremisesShortcut(beneficiaries, Key.P, ModifierKeys.Alt);
        RefreshWorkspace();
    }

    private void RegisterPremisesShortcut(WorkspaceAction action, Key key, ModifierKeys modifiers = ModifierKeys.Control)
    {
        var command = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(command, (_, _) => ExecuteWorkspaceAction(action),
            (_, args) => { args.CanExecute = !PremisesFlyout.IsOpen && action.IsEnabled; args.Handled = true; }));
        InputBindings.Add(new KeyBinding(command, key, modifiers));
    }

    private void RefreshWorkspace()
    {
        if (SectionCommands is null || QuickAccessCommands is null) return;
        SectionCommands.ItemsSource = workspaceActions.Where(action => action.Section == workspaceSection
            && (!action.BranchReportOnly || CanViewBranchReports())).ToArray();
        QuickAccessCommands.ItemsSource = workspaceActions.Where(action => action.Section is "operations" or "reference").ToArray();
    }

    private void WorkspaceSection_Checked(object sender, RoutedEventArgs e)
    {
        workspaceSection = (string)((System.Windows.Controls.RadioButton)sender).Tag;
        RefreshWorkspace();
    }

    private void QuickAccess_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WorkspaceAction action })
            ExecuteWorkspaceAction(action);
    }

    private void ExecuteWorkspaceAction(WorkspaceAction action)
    {
        if (!PremisesFlyout.IsOpen && action.IsEnabled) action.Open();
    }

    #region عرض وتعديل تسمية الموقع من الإعدادات
    // يقصر شاشة تعديل الموقع على من يملك صلاحية المواقع وفي جلسة مرتبطة بموقع.
    private static bool CanManageLocationName() => PremisesSection.User?.forlocation == true && App.location is not null;

    // يعرض بيانات الموقع الحالي ويحدّث شارة الرئيسية بعد اعتماد تغيير الاسم.
    private void OpenLocationSettings()
    {
        if (!CanManageLocationName() || App.location is not { } currentLocation) return;
        var window = new Inventory_System.support_Data.LocationSettingsWindow(currentLocation) { Owner = this };
        if (window.ShowDialog() == true)
            HeaderLocationName.Text = currentLocation.Location;
    }
    #endregion

    #region فتح بيانات المستفيدين من المقرات
    private static bool CanManageBeneficiaries() => PremisesSection.User?.benef_check == true && App.location is not null;

    private void OpenBeneficiaries()
    {
        // يعاد فحص الصلاحية عند التنفيذ قبل فتح نافذة المستفيدين الحالية.
        if (!CanManageBeneficiaries()) return;
        new benef_window { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }
    #endregion

    #region فتح شاشات الأثاث بصلاحية الحساب وموقع الدخول
    private static bool CanManageFurniture() => PremisesSection.User?.forfut == true && App.location is not null;

    private void OpenFurnitureInventory()
    {
        if (!CanManageFurniture()) return;
        new FurnitureInventoryWindow { Owner = this }.ShowDialog();
    }

    // يفتح شاشة تقارير الأثاث من تبويب التقارير مع إعادة فحص صلاحية الحصر.
    private void OpenFurnitureReports()
    {
        if (!CanManageFurniture()) return;
        new FurnitureReportsWindow { Owner = this }.ShowDialog();
    }

    #region فتح واجهة تقارير الفروع
    // تحمي واجهة تقارير الفروع بصلاحيتها المستقلة قبل عرض ملخص الفروع.
    private static bool CanViewBranchReports() => PremisesSection.User?.branch_report == true
        && App.location?.Branch_ID == 21;

    private void OpenBranchReports(PremisesKind kind)
    {
        if (!CanViewBranchReports()) return;
        new BranchReportsWindow(kind) { Owner = this }.ShowDialog();
    }

    // تفتح لوحة إحصائيات المعاملات السنوية مع إعادة التحقق من صلاحية تقارير الفروع.
    private void BranchWorkStatisticsMenu_Click(object sender, RoutedEventArgs e)
    {
        OpenBranchWorkStatistics();
    }

    private void BranchFurnitureReportsMenu_Click(object sender, RoutedEventArgs e) => OpenBranchFurnitureReports();

    // يفتح شاشة الإحصائية السنوية بعد التحقق من صلاحية تقارير الفروع.
    private void OpenBranchWorkStatistics()
    {
        if (!CanViewBranchReports()) return;
        new BranchWorkStatisticsWindow { Owner = this }.ShowDialog();
    }

    // يفتح تقرير الأثاث الشامل لجميع الفروع مع مرشح داخلي للفرع.
    private void OpenBranchFurnitureReports()
    {
        if (!CanViewBranchReports()) return;
        new BranchFurnitureReportsWindow { Owner = this }.ShowDialog();
    }
    #endregion

    private void OpenFurnitureCatalog(bool types)
    {
        if (!CanManageFurniture()) return;
        // لكل بيان مساعد نافذته المستقلة المملوكة للرئيسية.
        if (types) new FurnitureTypeWindow { Owner = this }.ShowDialog();
        else new FurnitureClassWindow { Owner = this }.ShowDialog();
    }
    #endregion

    #region فتح قائمة تقارير العقارات المملوكة
    // يفتح قائمة التقارير المجمعة بعد إعادة فحص صلاحية تقارير المقرات بحسب نوع الحصر.
    private void OpenPremisesReports(PremisesKind kind)
    {
        if (!PremisesSection.CanReport(kind)) return;
        // نعيد استخدام لوحة أقسام المقرات نفسها حتى تظهر التقارير فوق الرئيسية ببلاطاتها المعتمة.
        selectedKind = kind;
        premisesReportSelection = true;
        PremisesFlyoutTitle.Text = "تقارير حصر العقارات " + (kind == PremisesKind.Rented ? "المؤجرة" : "المملوكة");
        string buildingKind = kind == PremisesKind.Rented ? "المباني المؤجرة" : "المباني المملوكة";
        // تقتصر قائمة التقارير على تقارير السجلات، وتُستبعد منها بيانات المقرات وأرقام الهواتف.
        PremisesChoices.ItemsSource = PremisesSection.All
            .Where(section => section.Register is not (PremisesRegister.Archive
                or PremisesRegister.Locations or PremisesRegister.PhoneNumbers))
            .Select(section => new PremisesCard(section, true,
                section.Register == PremisesRegister.PhoneBills
                        ? $"استعراض تقارير فواتير خطوط الهاتف لـ{buildingKind}."
                    : section.Register == PremisesRegister.Insurance
                        ? $"استعراض تقارير عقود التأمين لـ{buildingKind}."
                    : section.Register == PremisesRegister.Services
                        ? $"استعراض تقارير عقود شركات الخدمات لـ{buildingKind}."
                    : $"استعراض تقرير {section.Title} لـ{buildingKind}."))
            .ToArray();
        PremisesFlyout.IsOpen = true;
        Dispatcher.InvokeAsync(() => ClosePremisesFlyoutButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
    #endregion

    #region فتح إحصائية المصروفات والديون للمقرات
    // تسمح الإحصائية فقط بأنواع المقرات التي يملك المستخدم صلاحية تقاريرها.
    private static bool CanViewPremisesStatistics() =>
        App.location is not null && (PremisesSection.CanReport(PremisesKind.Owned)
            || PremisesSection.CanReport(PremisesKind.Rented));

    // يفتح شاشة الإحصائية القديمة المنقولة بحسابات EF Core وصلاحيات التقارير الحالية.
    private void OpenPremisesStatistics()
    {
        bool owned = PremisesSection.CanReport(PremisesKind.Owned);
        bool rented = PremisesSection.CanReport(PremisesKind.Rented);
        if (!CanViewPremisesStatistics() || !owned && !rented) return;
        new PremisesStatisticsReportWindow(premisesData, owned, rented) { Owner = this }.ShowDialog();
    }
    #endregion

    private static bool CanOpenPremises(PremisesKind kind) =>
        PremisesSection.All.Any(section => section.CanOpen(kind));

    private void OpenPremises(PremisesKind kind)
    {
        if (!CanOpenPremises(kind)) return;
        premisesReportSelection = false;
        selectedKind = kind;
        PremisesFlyoutTitle.Text = "حصر " + PremisesSection.KindName(kind);
        PremisesChoices.ItemsSource = PremisesSection.All.Select(section => new PremisesCard(section,
            section.CanOpen(kind), section.Title)).ToArray();
        PremisesFlyout.IsOpen = true;
        Dispatcher.InvokeAsync(() => ClosePremisesFlyoutButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void PremisesCard_Click(object sender, RoutedEventArgs e)
    {
        if (PremisesFlyout.IsOpen && sender is FrameworkElement { DataContext: PremisesCard { IsEnabled: true } card })
            OpenRegister(selectedKind, card.Section, report: premisesReportSelection);
    }

    private void OpenRegister(PremisesKind kind, PremisesSection section, bool report = false)
    {
        // تُفحص صلاحية القسم أو التقرير قبل إنشاء النافذة المستهدفة.
        if (report ? !PremisesSection.CanReport(kind) : !section.CanOpen(kind)) return;

        Window window;
        // يفتح خيار العقود شاشة التقرير الأصلية بمرشحات التاريخ والمستفيد والطباعة.
        if (report && section.Register == PremisesRegister.Contracts)
            window = new OwnedContractsReportWindow(premisesData, kind);
        // يفتح تقارير فواتير المياه للمباني المملوكة بقوالب المبنى والتاريخ والعداد.
        else if (report && section.Register == PremisesRegister.Water)
            window = new OwnedWaterReportWindow(premisesData, kind);
        // يفتح تقارير فواتير الكهرباء المملوكة بالمرشحات والقوالب الثلاثة.
        else if (report && section.Register == PremisesRegister.Power)
            window = new OwnedPowerReportWindow(premisesData, kind);
        // يفتح تقارير فواتير خطوط الهاتف للمباني المملوكة بقوالب المبنى والتاريخ ورقم الهاتف.
        else if (report && section.Register == PremisesRegister.PhoneBills)
            window = new OwnedPhoneReportWindow(premisesData, kind);
        // يفتح تقارير عقود التأمين للمباني المملوكة بحسب المبنى والتاريخ والشركة والنوع.
        else if (report && section.Register == PremisesRegister.Insurance)
            window = new OwnedInsuranceReportWindow(premisesData, kind);
        // يفتح تقرير عقود شركات الخدمات بقوالب المبنى والتاريخ والشركة ونوع التعاقد.
        else if (report && section.Register == PremisesRegister.Services)
            window = new OwnedServiceReportWindow(premisesData, kind);
        // نوع الأرشيف يعزل جداول المملوك والمؤجر مع صلاحية كل نوع وموقع الدخول الحالي.
        else if (!report && section.Register == PremisesRegister.Archive)
            window = new ArchiveWindow((int)kind);
        // يفتح كرت بيانات المقرات المملوكة الواجهة المخصصة التي أضافها المستخدم.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Locations)
            window = new owned_Building_Window();
        // يفتح زر عقود المباني المملوكة واجهة العقود المخصصة بعد اجتياز فحص الصلاحية أعلاه.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Contracts)
            window = new owned_Contracts();
        // يفتح زر فواتير كهرباء المباني المملوكة واجهة العدادات الجديدة بعد التحقق من صلاحية الكهرباء.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Power)
            window = new owned_Power_Window();
        // يفتح زر فواتير مياه المباني المملوكة واجهة العدادات الجديدة بعد التحقق من صلاحية المياه.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Water)
            window = new owned_Water_Window();
        // تفتح فواتير الهاتف بالشاشة المنقولة، مع بقاء فحص الصلاحية والملكية المشتركين.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.PhoneBills)
            window = new owned_Phone_Window();
        // تعرض بطاقة الخدمات العقود بالشاشة المخصصة بعد اجتياز فحص صلاحية شركات الخدمات.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Services)
            window = new owned_Service_Window();
        // تفتح بطاقة التأمين للمملوك النافذة المخصصة بعد اجتياز فحص صلاحية عقود التأمين.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.Insurance)
            window = new owned_Insurance_Window();
        // أرقام الهواتف مستقلة عن فواتير الهاتف وتستخدم صلاحية الحصر المخصصة لها.
        else if (!report && kind == PremisesKind.Owned && section.Register == PremisesRegister.PhoneNumbers)
            window = new owned_Inventory_Phones_Lines_Window();
        // واجهات المؤجرة تقرأ وتكتب جداول الإيجار وتستخدم نفس تصاميم ونماذج شاشات المملوكة.
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Locations)
            window = new leased_Building_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Contracts)
            window = new leased_Contracts();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Power)
            window = new leased_Power_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Water)
            window = new leased_Water_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.PhoneBills)
            window = new leased_Phone_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Services)
            window = new leased_Service_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.Insurance)
            window = new leased_Insurance_Window();
        else if (!report && kind == PremisesKind.Rented && section.Register == PremisesRegister.PhoneNumbers)
            window = new leased_Inventory_Phones_Lines_Window();
        else
            window = new PremisesWindow(premisesData, kind, section, report);

        // تبقى لوحة الأقسام مفتوحة خلف الشاشة المختارة للعودة إليها واختيار قسم آخر.
        window.Owner = this;
        window.ShowDialog();
    }

    private void ClosePremisesFlyout_Click(object sender, RoutedEventArgs e) => PremisesFlyout.IsOpen = false;

    private void PremisesPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !PremisesFlyout.IsOpen) return;
        PremisesFlyout.IsOpen = false;
        e.Handled = true;
    }

    // يعرض تعريفًا بصريًا بالمنظومة وشعار المؤسسة ومعلومات الإصدار بدل الرسالة النصية المختصرة.
    private void ShowPremisesAbout() => new AboutSystemWindow { Owner = this }.ShowDialog();
    #endregion

    #region فتح شركات الخدمات وأنواع التعاقد من البيانات المساعدة
    private static bool CanManageServiceLookup(bool isType) =>
        PremisesSection.User is { } user && App.location is not null && (isType ? user.servtype : user.serv_benf);

    private void OpenServiceLookup(bool isType)
    {
        // نعيد فحص الصلاحية قبل الإنشاء؛ لا نحتاج اختيار مبنى لفتح قوائم الفرع والموقع الحاليين.
        var location = App.location;
        if (location is null || !CanManageServiceLookup(isType)) return;
        var scope = new ServiceScope(location.Branch_ID, location.Location_ID, location.Location);
        new ServiceLookupWindow(scope, isType) { Owner = this }.ShowDialog();
    }
    #endregion

    #region فتح شركات التأمين وأنواعه من البيانات المساعدة
    private static bool CanManageInsuranceLookup(bool isType) =>
        PremisesSection.User is { } user && App.location is not null && (isType ? user.sectype : user.sec_benef);

    private void OpenInsuranceLookup(bool isType)
    {
        // يفتح المسار نفسه من القائمة والوصول السريع، دون اشتراط تحديد مبنى.
        var location = App.location;
        if (location is null || !CanManageInsuranceLookup(isType)) return;
        var scope = new ServiceScope(location.Branch_ID, location.Location_ID, location.Location);
        new InsuranceLookupWindow(scope, isType) { Owner = this }.ShowDialog();
    }
    #endregion

    #region فتح الإدارات والأقسام والوحدات من البيانات المساعدة
    private static bool CanManageOrganizations() => PremisesSection.User?.mang_check == true && App.location != null;
    private void OpenOrganizations(bool sections)
    {
        if (!CanManageOrganizations() || App.location is not { } location) return;
        new OrganizationLookupWindow(new ServiceScope(location.Branch_ID, location.Location_ID, location.Location), sections)
            { Owner = this }.ShowDialog();
    }
    #endregion

}
