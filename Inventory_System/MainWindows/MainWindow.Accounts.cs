using Inventory_System.Accounts;
using Inventory_System.Dashboard;
using Inventory_System.Models;
using System.Windows;

namespace Inventory_System.MainWindows;

public partial class MainWindow
{
    #region التحقق من صلاحيات الحسابات
    // لا يفتح إدارة الحسابات إلا مستخدم نشط يحمل صلاحية إدارة المستخدمين.
    private static T_SystemUser? AccountWorkspaceUser =>
        (App.appuser ?? App.login_user) is { st: not false } user ? user : null;

    private static bool CanManageUserAccounts() => AccountWorkspaceUser?.foruser == true;
    private static bool CanChangeOwnPassword() => AccountWorkspaceUser is not null;
    #endregion

    #region فتح إدارة المستخدمين وتغيير كلمة المرور
    // يفتح نافذة المستخدمين ويعيد تحديث عنوان الحساب وقائمة الإعدادات بعد إغلاقها.
    private void OpenUsersWindow()
    {
        if (!CanManageUserAccounts()) return;
        // يخفي أزرار نافذة الرئيسية خلف شاشة المستخدمين كي لا تظهر كأزرار أصلية فوق اللوحة.
        var closeVisibility = CloseWindowButton.Visibility;
        var maximizeVisibility = MaximizeWindowButton.Visibility;
        var minimizeVisibility = MinimizeWindowButton.Visibility;
        CloseWindowButton.Visibility = Visibility.Collapsed;
        MaximizeWindowButton.Visibility = Visibility.Collapsed;
        MinimizeWindowButton.Visibility = Visibility.Collapsed;
        try
        {
            new UsersWindow { Owner = this }.ShowDialog();
        }
        finally
        {
            CloseWindowButton.Visibility = closeVisibility;
            MaximizeWindowButton.Visibility = maximizeVisibility;
            MinimizeWindowButton.Visibility = minimizeVisibility;
        }
        lus.Text = App.usname ?? string.Empty;
        RefreshWorkspace();
    }

    // يفتح نموذج تغيير كلمة مرور الحساب الحالي بعد التأكد من استمرار الجلسة.
    private void OpenPasswordChangeWindow()
    {
        if (!CanChangeOwnPassword()) return;
        new Password_Change { Owner = this }.ShowDialog();
    }
    #endregion
}
