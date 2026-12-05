using Inventory_System.converts;
using Inventory_System.Dashboard;
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using MahApps.Metro.Controls;
using Microsoft.EntityFrameworkCore;
using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Inventory_System.MainWindows;

public partial class BranchLocationSetupWindow : MetroWindow
{
    #region حالة إضافة موقع الفرع
    private readonly T_Branch branch;
    private readonly T_SystemUser user;
    private bool saving;

    // يحتفظ ببيانات الفرع والحساب ليحفظ الموقع ويربطه بالحساب ضمن عملية واحدة.
    internal BranchLocationSetupWindow(T_Branch branch, T_SystemUser user)
    {
        this.branch = branch;
        this.user = user;
        InitializeComponent();
        BranchNameText.Text = branch.Branch;
        LocationNameInput.Focus();
    }

    internal T_Location? CreatedLocation { get; private set; }
    #endregion

    #region حفظ الموقع وربطه بحساب الدخول
    // يتحقق من اسم الموقع ثم يحفظه للفرع ويربط الحساب به قبل السماح بمتابعة الدخول.
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        FieldFeedback.Clear(LocationNameInput);
        string locationName = LocationNameInput.EditValue?.ToString()?.Trim() ?? string.Empty;
        if (locationName.Length == 0)
        {
            FieldFeedback.Reject(LocationNameInput, "أدخل اسم الموقع الإداري.");
            return;
        }
        if (locationName.Length > 200)
        {
            FieldFeedback.Reject(LocationNameInput, "لا يتجاوز اسم الموقع 200 حرف.");
            return;
        }
        if (saving) return;

        saving = true;
        try
        {
            DbContextHelper.InitOptions(App.ConnectionString);
            await using var db = new Cont_maintContext(DbContextHelper.Options!);
            var dbBranch = await db.T_Branches.SingleOrDefaultAsync(item => item.Branch_ID == branch.Branch_ID);
            var dbUser = await db.T_SystemUsers.SingleOrDefaultAsync(item =>
                item.User_ID == user.User_ID && item.Branch_ID == branch.Branch_ID && item.st == true);
            if (dbBranch is null || dbUser is null)
            {
                UiMessages.Show(this, "تعذّرت إضافة الموقع", "لم يعد الفرع أو حساب المستخدم متاحًا. أعد تسجيل الدخول.",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var existing = await db.T_Locations.FirstOrDefaultAsync(item =>
                item.Branch_ID == branch.Branch_ID && item.Location == locationName);
            if (existing is not null)
            {
                dbUser.Location = existing.Location;
                await db.SaveChangesAsync();
                existing.Branch = dbBranch;
                user.Location = existing.Location;
                CreatedLocation = existing;
                DialogResult = true;
                return;
            }

            // يولد إطار البيانات رقم الموقع ويضم حفظه وربطه باسم موقع الحساب معًا.
            var location = new T_Location
            {
                Branch_ID = branch.Branch_ID,
                Location = locationName,
                Date_Modify = DateOnly.FromDateTime(DateTime.Today),
                Branch = dbBranch
            };
            db.T_Locations.Add(location);
            dbUser.Location = locationName;
            await db.SaveChangesAsync();
            user.Location = locationName;
            CreatedLocation = location;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessages.Show(this, "تعذّرت إضافة الموقع", ex.Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { saving = false; }
    }
    #endregion

    #region إلغاء إضافة الموقع
    // يغلق الإلغاء النافذة دون حفظ؛ شاشة الدخول ستنهي التطبيق عند عدم إنشاء موقع.
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!saving) DialogResult = false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Cancel_Click(sender, e);
        e.Handled = true;
    }
    #endregion
}
