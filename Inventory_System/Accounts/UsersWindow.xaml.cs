using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.converts;
using Inventory_System.dbContext;
using Inventory_System.Models;
using DevExpress.Data.Filtering;
using DevExpress.Xpf.Grid;
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Inventory_System.Accounts;

public partial class UsersWindow : MahApps.Metro.Controls.MetroWindow
{
    #region بيانات المستخدمين والصلاحيات
    private readonly ObservableCollection<T_SystemUser> visibleUsers = [];
    private readonly List<PermissionEntry> generalPermissions = [];
    private readonly List<PermissionEntry> ownedPermissions = [];
    private readonly List<PermissionEntry> rentedPermissions = [];
    private List<T_SystemUser> activeUsers = [];
    private T_SystemUser? editingUser;
    private bool isNewUser;
    private bool isBusy;
    private bool isRefreshing;
    private bool suppressPermissionEvents;
    private bool isPasting;

    // يربط اسم الصلاحية وعبارتها بخانة الاختيار، ثم يزامن التغيير مع سجل الحساب الجاري تحريره.
    private sealed class PermissionEntry(string propertyName, string title, Action<PermissionEntry, bool> changed) : INotifyPropertyChanged
    {
        private bool isChecked;
        public string PropertyName { get; } = propertyName;
        public string Title { get; } = title;
        public bool IsChecked
        {
            get => isChecked;
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                changed(this, value);
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    #endregion

    #region تهيئة الواجهة والصلاحيات المعروضة
    public UsersWindow()
    {
        InitializeComponent();
        gridUsers.ItemsSource = visibleUsers;

        // تُعرض صلاحيات هذه المنظومة حسب حقولها الفعلية ولا تُستعار أسماء صلاحيات الصيانة.
        AddPermissions(generalPermissions,
            (nameof(T_SystemUser.forlocation), "المقرات"),
            (nameof(T_SystemUser.forservices), "الخدمات"), (nameof(T_SystemUser.mang_check), "الإدارات والأقسام"),
            (nameof(T_SystemUser.foruser), "إدارة المستخدمين"),
            (nameof(T_SystemUser.forfut), "حصر الأثاث"), (nameof(T_SystemUser.sectype), "أنواع التأمين"),
            (nameof(T_SystemUser.sec_benef), "شركات التأمين"),
            (nameof(T_SystemUser.benef_check), "المستفيدون"), (nameof(T_SystemUser.serv_benf), "شركات الخدمات"),
            (nameof(T_SystemUser.branch_report), "تقارير الفروع"));
        AddPermissions(ownedPermissions,
            (nameof(T_SystemUser.forowbuild), "بيانات المقرات"), (nameof(T_SystemUser.forowline), "فواتير الهاتف"),
            (nameof(T_SystemUser.forowelc), "فواتير الكهرباء"), (nameof(T_SystemUser.forowwat), "فواتير المياه"),
            (nameof(T_SystemUser.forowsec), "عقود التأمين"), (nameof(T_SystemUser.forowserv), "عقود الخدمات"),
            (nameof(T_SystemUser.forowcont), "العقود"), (nameof(T_SystemUser.forowphon), "أرقام الهواتف"),
            (nameof(T_SystemUser.forowarch), "أرشيف المستندات"), (nameof(T_SystemUser.forowrepo), "التقارير"));
        AddPermissions(rentedPermissions,
            (nameof(T_SystemUser.forrebuild), "بيانات المقرات"), (nameof(T_SystemUser.forreline), "فواتير الهاتف"),
            (nameof(T_SystemUser.forreelc), "فواتير الكهرباء"), (nameof(T_SystemUser.forrewat), "فواتير المياه"),
            (nameof(T_SystemUser.forresec), "عقود التأمين"), (nameof(T_SystemUser.forreserv), "عقود الخدمات"),
            (nameof(T_SystemUser.forrecont), "العقود"), (nameof(T_SystemUser.forrephon), "أرقام الهواتف"),
            (nameof(T_SystemUser.forrearch), "أرشيف المستندات"), (nameof(T_SystemUser.forrerepo), "التقارير"));

        GeneralPermissions.ItemsSource = generalPermissions;
        OwnedPermissions.ItemsSource = ownedPermissions;
        RentedPermissions.ItemsSource = rentedPermissions;
    }

    // ينشئ قائمة العرض المرتبطة بحقول الصلاحيات الموجودة في نموذج المستخدم.
    private void AddPermissions(List<PermissionEntry> target, params (string Property, string Title)[] definitions)
    {
        foreach (var definition in definitions)
            target.Add(new PermissionEntry(definition.Property, definition.Title, PermissionChanged));
    }

    private IEnumerable<PermissionEntry> AllPermissions => generalPermissions.Concat(ownedPermissions).Concat(rentedPermissions);
    #endregion

    #region تحميل المستخدمين والبحث
    // يعرض الحسابات النشطة فقط ويعيد تطبيق عبارة البحث بعد كل تحديث.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var currentUser = CurrentUser;
        if (currentUser?.foruser != true || App.location is not { } location
            || currentUser.Branch_ID != location.Branch_ID)
        {
            UiMessages.Show(this, Title, "يتطلب فتح إدارة المستخدمين صلاحيتها وأن يكون الحساب تابعًا للفرع الحالي.", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }
        await RefreshUsersAsync();
    }

    private T_SystemUser? CurrentUser => (App.appuser ?? App.login_user) is { st: not false } user ? user : null;

    private async Task RefreshUsersAsync()
    {
        if (isRefreshing) return;
        isRefreshing = true;
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            var location = App.location;
            if (location is null) return;
            activeUsers = await db.T_SystemUsers.AsNoTracking()
                .Where(user => user.st == true && user.Branch_ID == location.Branch_ID
                    && user.Location == location.Location)
                .OrderBy(user => user.User_Name)
                .ToListAsync();
            ApplySearch();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("تعذّر تحميل قائمة المستخدمين: {0}", ex.GetType().Name);
            UiMessages.Show(this, Title, "تعذّر تحميل المستخدمين. تحقق من اتصال قاعدة البيانات ثم حاول مرة أخرى.",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { isRefreshing = false; }
    }

    private void ApplySearch()
    {
        visibleUsers.Clear();
        foreach (var user in activeUsers) visibleUsers.Add(user);
        txtUsersCount.Text = activeUsers.Count.ToString("N0");
    }

    // يطبق البحث السريع على اسم الحساب مع مراعاة اختلاف أشكال الأحرف العربية.
    private void View_SearchStringToFilterCriteria(object sender, SearchStringToFilterCriteriaEventArgs e)
    {
        if (isPasting || string.IsNullOrWhiteSpace(e.SearchString))
        {
            e.Filter = null;
            e.Highlighting = null;
            return;
        }
        string search = e.SearchString.Trim();
        var filters = GetArabicSearchVariants(search)
            .Select(value => (CriteriaOperator)new FunctionOperator(FunctionOperatorType.StartsWith,
                new OperandProperty(nameof(T_SystemUser.User_Name)), new OperandValue(value)))
            .ToList();
        e.Filter = filters.Count == 1 ? filters[0] : new GroupOperator(GroupOperatorType.Or, filters);
        e.Highlighting = [new(nameof(T_SystemUser.User_Name), search)];
    }

    private static IEnumerable<string> GetArabicSearchVariants(string text)
    {
        var variants = new HashSet<string>(StringComparer.Ordinal) { text };
        string rest = text.Length > 1 ? text[1..] : string.Empty;
        switch (text[0])
        {
            case 'ا': case 'أ': case 'إ': case 'آ':
                foreach (char first in new[] { 'ا', 'أ', 'إ', 'آ' }) variants.Add(first + rest);
                break;
            case 'ي': case 'ى': case 'ئ':
                foreach (char first in new[] { 'ي', 'ى', 'ئ' }) variants.Add(first + rest);
                break;
            case 'و': case 'ؤ':
                variants.Add("و" + rest); variants.Add("ؤ" + rest); break;
            case 'ه': case 'ة':
                variants.Add("ه" + rest); variants.Add("ة" + rest); break;
        }
        return variants;
    }

    private void TxtName_Loaded(object sender, RoutedEventArgs e) => txtSearch.NullText = "ابحث باسم المستخدم...";

    private void TxtName_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        isPasting = true;
        Dispatcher.BeginInvoke(new Action(() => isPasting = false), DispatcherPriority.Background);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshUsersAsync();
    #endregion

    #region فتح محرر المستخدم
    // يحمّل نسخة مستقلة من بيانات الحساب كي لا تتغير البطاقة قبل اعتماد الحفظ.
    private async void UserCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement card || IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (card.DataContext is CardData cardData && cardData.RowHandle.Value >= 0)
            gridUsers.View.FocusedRowHandle = cardData.RowHandle.Value;
        if (e.ClickCount != 2 || card.Tag is not int userId) return;
        e.Handled = true;
        await LoadUserForEditingAsync(userId);
    }

    // يحمّل نسخة مستقلة من بيانات الحساب كي لا تتغير البطاقة قبل اعتماد الحفظ.
    private async Task LoadUserForEditingAsync(int userId)
    {
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            var location = App.location;
            if (location is null) return;
            var account = await db.T_SystemUsers.AsNoTracking().SingleOrDefaultAsync(user => user.User_ID == userId
                && user.st == true && user.Branch_ID == location.Branch_ID && user.Location == location.Location);
            if (account is null)
            {
                UiMessages.Show(this, Title, "لم يعد الحساب موجودًا أو أنه غير نشط.", MessageBoxButton.OK, MessageBoxImage.Warning);
                await RefreshUsersAsync();
                return;
            }
            OpenEditor(account, isNew: false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("تعذّر فتح حساب المستخدم: {0}", ex.GetType().Name);
            UiMessages.Show(this, Title, "تعذّر تحميل بيانات الحساب. حاول مرة أخرى.", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool IsInsideButton(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is System.Windows.Controls.Button) return true;
            element = element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }

    private void NewUser_Click(object sender, RoutedEventArgs e)
    {
        if (isBusy || CurrentUser?.foruser != true) return;
        var account = new T_SystemUser
        {
            User_Name = string.Empty,
            PassWord = string.Empty,
            Location = App.location?.Location ?? string.Empty,
            Branch_ID = App.location?.Branch_ID ?? 0,
            Date_Modify = DateOnly.FromDateTime(DateTime.Today),
            Adj = 0,
            st = true
        };
        OpenEditor(account, isNew: true);
    }

    private void OpenEditor(T_SystemUser account, bool isNew)
    {
        editingUser = account;
        isNewUser = isNew;
        suppressPermissionEvents = true;
        permissionFlyoutPanel.DataContext = account;
        txtPanelTitle.Text = isNew ? "إضافة مستخدم جديد" : "صلاحيات المستخدم";
        txtUserName.Text = account.User_Name ?? string.Empty;
        txtPassword.Clear();
        txtConfirmPassword.Clear();
        txtPasswordLabel.Text = isNew ? "كلمة المرور" : "كلمة مرور جديدة (اختياري)";
        btnApplyPermissionChanges.Content = isNew ? "إضافة المستخدم" : "حفظ التعديلات";
        foreach (var permission in AllPermissions)
            permission.IsChecked = ReadPermission(account, permission.PropertyName);
        FieldFeedback.Clear(txtUserName);
        FieldFeedback.Clear(txtPassword);
        FieldFeedback.Clear(txtConfirmPassword);
        edit_panel.IsOpen = true;
        suppressPermissionEvents = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => txtUserName.Focus()));
    }
    #endregion

    #region تحديث عناصر الصلاحيات
    // يكتب التغيير المباشر على كائن الحساب مع إبقاء بقية الصلاحيات المحفوظة كما هي.
    private void PermissionChanged(PermissionEntry entry, bool enabled)
    {
        if (suppressPermissionEvents || editingUser is null) return;
        WritePermission(editingUser, entry.PropertyName, enabled);
    }

    // ينقل Enter بين خانات اسم المستخدم وكلمة المرور ثم إلى قائمة الصلاحيات.
    private void txtUserName_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) txtPassword.Focus();
    }

    private void txtUserName_EditValueChanging(object sender, DevExpress.Xpf.Editors.EditValueChangingEventArgs e) =>
        FieldFeedback.Clear(txtUserName);

    private void txtPassword_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) txtConfirmPassword.Focus();
    }

    private void txtPassword_EditValueChanged(object sender, DevExpress.Xpf.Editors.EditValueChangedEventArgs e) =>
        FieldFeedback.Clear(txtPassword);

    private void txtConfirmPassword_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            FindVisualChildren<System.Windows.Controls.CheckBox>(GeneralPermissions).FirstOrDefault()?.Focus();
    }

    private void txtConfirmPassword_EditValueChanged(object sender, DevExpress.Xpf.Editors.EditValueChangedEventArgs e) =>
        FieldFeedback.Clear(txtConfirmPassword);

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in FindVisualChildren<T>(child)) yield return descendant;
        }
    }

    private static bool ReadPermission(T_SystemUser user, string propertyName) =>
        (bool)(typeof(T_SystemUser).GetProperty(propertyName)?.GetValue(user) ?? false);

    private static void WritePermission(T_SystemUser user, string propertyName, bool value) =>
        typeof(T_SystemUser).GetProperty(propertyName)?.SetValue(user, value);
    #endregion

    #region حفظ إضافة المستخدم أو تعديل بياناته
    // يتحقق من الاسم وكلمة المرور الفعلية والصلاحيات ثم يحفظ التغييرات في قاعدة المنظومة.
    private void ApplyPermissionChanges_Click(object sender, RoutedEventArgs e) => SaveUser_Click(sender, e);

    private async void SaveUser_Click(object sender, RoutedEventArgs e)
    {
        if (isBusy || editingUser is null || CurrentUser?.foruser != true) return;
        if (App.location is not { } currentLocation || CurrentUser.Branch_ID != currentLocation.Branch_ID
            || editingUser.Branch_ID != currentLocation.Branch_ID
            || editingUser.Location != currentLocation.Location)
        {
            UiMessages.Show(this, Title, "لا يمكن حفظ مستخدم خارج الفرع والموقع الحاليين.",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            CloseEditor();
            await RefreshUsersAsync();
            return;
        }
        string name = txtUserName.Text.Trim();
        string password = txtPassword.Password;
        string confirmation = txtConfirmPassword.Password;

        if (string.IsNullOrWhiteSpace(name)) { ShowEditorError("أدخل اسم المستخدم.", txtUserName); return; }
        if (name.Length > 50) { ShowEditorError("اسم المستخدم لا يتجاوز 50 حرفًا.", txtUserName); return; }
        if (isNewUser && string.IsNullOrWhiteSpace(password)) { ShowEditorError("أدخل كلمة مرور للمستخدم الجديد.", txtPassword); return; }
        if (!string.IsNullOrEmpty(password) && password.Length < 3) { ShowEditorError("كلمة المرور يجب أن تتكون من 3 خانات على الأقل.", txtPassword); return; }
        if ((!string.IsNullOrEmpty(password) || !string.IsNullOrEmpty(confirmation)) && password != confirmation)
        {
            ShowEditorError("كلمة المرور وتأكيدها غير متطابقين.", txtConfirmPassword);
            return;
        }
        if (isNewUser && string.IsNullOrWhiteSpace(editingUser.Location))
        {
            UiMessages.Show(this, Title, "تعذر تحديد موقع الدخول لإنشاء المستخدم.", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (!AllPermissions.Any(permission => permission.IsChecked))
        {
            UiMessages.Show(this, Title, "فعّل صلاحية واحدة على الأقل للحساب.", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string encodedPassword = string.IsNullOrEmpty(password) ? string.Empty : App.encrypt(password);
        if (encodedPassword.Length > 12)
        {
            ShowEditorError("كلمة المرور أطول من الحد الذي تقبله قاعدة البيانات؛ اختر كلمة أقصر.", txtPassword);
            return;
        }

        SetBusyState(true);
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            bool duplicate = await db.T_SystemUsers.AnyAsync(user => user.User_Name == name
                && (isNewUser || user.User_ID != editingUser.User_ID));
            if (duplicate)
            {
                ShowEditorError("اسم المستخدم مستخدم بالفعل.", txtUserName);
                return;
            }

            T_SystemUser savedUser;
            bool adding = isNewUser;
            if (adding)
            {
                // يثبت الفرع والموقع من جلسة الدخول حتى لا ينشأ الحساب ضمن نطاق آخر.
                editingUser.Branch_ID = currentLocation.Branch_ID;
                editingUser.Location = currentLocation.Location;
                editingUser.User_Name = name;
                editingUser.PassWord = encodedPassword;
                editingUser.st = true;
                db.T_SystemUsers.Add(editingUser);
                savedUser = editingUser;
            }
            else
            {
                var existing = await db.T_SystemUsers.SingleOrDefaultAsync(user => user.User_ID == editingUser.User_ID
                    && user.st == true && user.Branch_ID == currentLocation.Branch_ID
                    && user.Location == currentLocation.Location);
                if (existing is null)
                {
                    UiMessages.Show(this, Title, "لم يعد الحساب موجودًا أو أنه غير نشط.", MessageBoxButton.OK, MessageBoxImage.Warning);
                    await RefreshUsersAsync();
                    return;
                }
                existing.User_Name = name;
                foreach (var permission in AllPermissions)
                    WritePermission(existing, permission.PropertyName, permission.IsChecked);
                if (!string.IsNullOrEmpty(password)) existing.PassWord = encodedPassword;
                savedUser = existing;
            }

            await db.SaveChangesAsync();
            UpdateSignedInUser(savedUser);
            CloseEditor();
            await RefreshUsersAsync();
            UiMessages.Show(this, Title, adding ? "تمت إضافة المستخدم بنجاح." : "تم حفظ بيانات المستخدم بنجاح.",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("تعذّر حفظ حساب المستخدم: {0}", ex.GetType().Name);
            UiMessages.Show(this, Title, "تعذّر حفظ بيانات المستخدم. تحقق من الاتصال ثم أعد المحاولة.",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusyState(false); }
    }

    private void SetBusyState(bool busy)
    {
        isBusy = busy;
        btnApplyPermissionChanges.IsEnabled = !busy;
        btnApplyPermissionChanges.Content = busy ? "جارٍ الحفظ..." : isNewUser ? "إضافة المستخدم" : "حفظ التعديلات";
    }

    // يزامن سجل المستخدم الحالي داخل الجلسة حتى تسري صلاحياته واسمه عند الرجوع للرئيسية.
    private static void UpdateSignedInUser(T_SystemUser savedUser)
    {
        if (App.login_user?.User_ID != savedUser.User_ID && App.appuser?.User_ID != savedUser.User_ID) return;
        App.login_user = App.appuser = savedUser;
        App.usname = savedUser.User_Name;
    }

    private void ShowEditorError(string message, System.Windows.Controls.Control field)
    {
        FieldFeedback.Reject(field, message);
    }
    #endregion

    #region إيقاف الحساب والتنظيف والإغلاق
    // يوقف الحساب منطقيًا بعد التأكيد ولا يحذف سجل المستخدم من قاعدة البيانات.
    private async void DeleteUser_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { CommandParameter: int userId } || isBusy) return;
        if ((App.login_user?.User_ID == userId) || (App.appuser?.User_ID == userId))
        {
            UiMessages.Show(this, Title, "لا يمكن إيقاف الحساب المستخدم حاليًا.", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!UiMessages.Confirm(this, "سيتم إيقاف هذا الحساب ومنع تسجيل الدخول به. هل تريد المتابعة؟")) return;

        SetBusyState(true);
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            var location = App.location;
            if (location is null) return;
            var user = await db.T_SystemUsers.SingleOrDefaultAsync(item => item.User_ID == userId && item.st == true
                && item.Branch_ID == location.Branch_ID && item.Location == location.Location);
            if (user is null) return;
            user.st = false;
            await db.SaveChangesAsync();
            await RefreshUsersAsync();
            UiMessages.Show(this, Title, "تم إيقاف الحساب.", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("تعذّر إيقاف حساب المستخدم: {0}", ex.GetType().Name);
            UiMessages.Show(this, Title, "تعذّر إيقاف الحساب. تحقق من الاتصال ثم أعد المحاولة.", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusyState(false); }
    }

    private void ClosePermissionFlyout_Click(object sender, RoutedEventArgs e) => CloseEditor();

    private void CloseEditor()
    {
        edit_panel.IsOpen = false;
        permissionFlyoutPanel.DataContext = null;
        editingUser = null;
        isNewUser = false;
        txtUserName.Clear();
        txtPassword.Clear();
        txtConfirmPassword.Clear();
        FieldFeedback.Clear(txtUserName);
        FieldFeedback.Clear(txtPassword);
        FieldFeedback.Clear(txtConfirmPassword);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (isBusy && btnApplyPermissionChanges.IsEnabled == false) e.Cancel = true;
    }

    // يحرك النافذة من ترويسة التصميم الخاصة بدل شريط Windows الافتراضي.
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    #endregion
}
