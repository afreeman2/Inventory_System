using DevExpress.Xpf.Editors;
using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.converts;
using Inventory_System.dbContext;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace Inventory_System.Accounts;

public partial class Password_Change : MahApps.Metro.Controls.MetroWindow
{
    #region حالة نافذة تغيير كلمة المرور
    private readonly int userId;
    private bool isSaving;
    #endregion

    #region تهيئة نافذة الحساب الحالي
    // تعرض اسم المستخدم المسجّل وتحتفظ بمعرّفه للتحقق قبل تغيير كلمة المرور.
    public Password_Change()
    {
        InitializeComponent();
        userId = App.login_user?.User_ID ?? 0;
        txtCurrentUser.Text = App.login_user?.User_Name ?? App.usname ?? string.Empty;
    }
    #endregion

    #region حفظ كلمة المرور بعد التحقق
    // يتحقق من الجلسة والكلمة الحالية والتأكيد، ثم يحدّث كلمة هذا الحساب وحده.
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (isSaving) return;
        string currentPassword = txtCurrentPassword.Password ?? string.Empty;
        string newPassword = txtNewPassword.Password ?? string.Empty;
        string confirmation = txtConfirmPassword.Password ?? string.Empty;

        if (userId <= 0 || App.login_user?.User_ID != userId)
        {
            ShowError("انتهت جلسة المستخدم. سجّل الدخول مجددًا.");
            return;
        }
        if (string.IsNullOrEmpty(currentPassword)) { ShowError("أدخل كلمة المرور الحالية.", txtCurrentPassword); return; }
        if (string.IsNullOrWhiteSpace(newPassword)) { ShowError("أدخل كلمة المرور الجديدة.", txtNewPassword); return; }
        if (newPassword.Length < 3) { ShowError("كلمة المرور الجديدة يجب أن تتكون من 3 خانات على الأقل.", txtNewPassword); return; }
        if (!string.Equals(newPassword, confirmation, StringComparison.Ordinal))
        {
            ShowError("تأكيد كلمة المرور لا يطابق كلمة المرور الجديدة.", txtConfirmPassword);
            return;
        }
        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            ShowError("اختر كلمة مرور مختلفة عن الحالية.", txtNewPassword);
            return;
        }

        string encodedCurrent = App.encrypt(currentPassword);
        string encodedNew = App.encrypt(newPassword);
        if (encodedNew.Length > 12)
        {
            ShowError("كلمة المرور تتجاوز الحد الذي تقبله قاعدة البيانات؛ اختر كلمة أقصر.", txtNewPassword);
            return;
        }

        SetSavingState(true);
        string? error = null;
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            // تقارن الكلمة المشفرة حرفيًا حتى لا يؤثر إعداد المقارنة غير الحساسة لحالة الأحرف في SQL Server.
            var account = await db.T_SystemUsers
                .Where(user => user.User_ID == userId && user.st == true
                    && EF.Functions.Collate(user.PassWord, "Latin1_General_100_BIN2") == encodedCurrent)
                .SingleOrDefaultAsync();
            if (account is null)
            {
                error = "كلمة المرور الحالية غير صحيحة، أو لم يعد الحساب نشطًا.";
            }
            else
            {
                account.PassWord = encodedNew;
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                App.login_user.PassWord = encodedNew;
                if (App.appuser?.User_ID == userId) App.appuser.PassWord = encodedNew;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("تعذّر تغيير كلمة المرور: {0}", ex.GetType().Name);
            error = "تعذّر حفظ كلمة المرور. تحقق من الاتصال ثم حاول مرة أخرى.";
        }
        finally { SetSavingState(false); }

        if (error is not null) { ShowError(error, error.Contains("الحالية", StringComparison.Ordinal) ? txtCurrentPassword : null); return; }

        ClearPasswordFields();
        UiMessages.Show(this, Title, "تم تغيير كلمة المرور بنجاح.", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
    }

    // يمنع الإغلاق المتكرر وقت حفظ الطلب ويحدّث عبارة الزر.
    private void SetSavingState(bool saving)
    {
        isSaving = saving;
        formPanel.IsEnabled = !saving;
        btnSave.IsEnabled = !saving;
        txtSaveLabel.Text = saving ? "جارٍ الحفظ..." : "حفظ كلمة المرور";
    }

    // يعرض سبب التحقق داخل النموذج ويركز على الخانة التي تحتاج إلى تصحيح.
    private void ShowError(string message, PasswordBoxEdit? field = null)
    {
        txtError.Text = message;
        errorPanel.Visibility = Visibility.Visible;
        if (field is not null) FieldFeedback.Reject(field, message);
    }
    #endregion

    #region تنظيف النموذج والإغلاق
    // يخفي الرسالة عند تعديل أي كلمة حتى لا تبقى مرتبطة بقيمة قديمة.
    private void PasswordField_EditValueChanged(object sender, EditValueChangedEventArgs e) =>
        errorPanel.Visibility = Visibility.Collapsed;

    private void ClearPasswordFields()
    {
        txtCurrentPassword.Clear();
        txtNewPassword.Clear();
        txtConfirmPassword.Clear();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!isSaving) Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e) => e.Cancel = isSaving;

    protected override void OnClosed(EventArgs e)
    {
        ClearPasswordFields();
        base.OnClosed(e);
    }

    // يسمح بسحب النافذة من الشريط المصمم بدل شريط Windows الافتراضي.
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!isSaving && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    #endregion
}
