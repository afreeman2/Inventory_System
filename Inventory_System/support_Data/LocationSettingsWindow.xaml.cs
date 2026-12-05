#nullable enable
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

namespace Inventory_System.support_Data;

public partial class LocationSettingsWindow : MetroWindow
{
    #region بيانات الموقع واتصال قاعدة البيانات
    // يحتفظ بموقع الجلسة ومصدر بياناته لعرض وتغيير التسمية فقط.
    private readonly T_Location location;
    private bool saving;

    public LocationSettingsWindow(T_Location currentLocation)
    {
        location = currentLocation;
        InitializeComponent();
        BranchNameText.Text = App.Branch_Name ?? currentLocation.Branch?.Branch ?? "غير محدد";
        LocationNameText.Text = currentLocation.Location;
        LocationIdText.Text = $"رقم الموقع: {currentLocation.Location_ID}";
    }

    // يجهز اتصال قاعدة المنظومة عند الحاجة إلى حفظ التسمية.
    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options
            ?? throw new InvalidOperationException("إعداد الاتصال بقاعدة البيانات غير جاهز."));
    }
    #endregion

    #region فتح لوحة التعديل وإدارة مسودتها
    // ينقل الاسم الحالي إلى المحرر قبل فتح لوحة التعديل السفلية.
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        LocationNameInput.EditValue = location.Location;
        FieldFeedback.Clear(LocationNameInput);
        LocationEditFlyout.IsOpen = true;
    }

    // يمسح أخطاء التحقق ويعيد الاسم المحفوظ إذا ألغى المستخدم التعديل.
    private void LocationEditFlyout_Changed(object sender, RoutedEventArgs e)
    {
        if (LocationEditFlyout.IsOpen) return;
        FieldFeedback.Clear(LocationNameInput);
        LocationNameInput.EditValue = location.Location;
    }
    #endregion

    #region حفظ تسمية الموقع مع الإبقاء على بياناته
    // يتحقق من التسمية ثم يحدث المفاتيح المرتبطة ذريًا ويحافظ على الموقع نفسه.
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        FieldFeedback.Clear(LocationNameInput);
        string newName = LocationNameInput.EditValue?.ToString()?.Trim() ?? string.Empty;
        if (newName.Length == 0)
        {
            FieldFeedback.Reject(LocationNameInput, "أدخل تسمية الموقع.");
            return;
        }
        if (newName.Length > 200)
        {
            FieldFeedback.Reject(LocationNameInput, "لا تتجاوز تسمية الموقع 200 حرف.");
            return;
        }
        if (saving) return;
        if (string.Equals(newName, location.Location, StringComparison.Ordinal))
        {
            LocationEditFlyout.IsOpen = false;
            return;
        }

        saving = true;
        try
        {
            await using var db = OpenContext();
            string oldName = location.Location;
            await InventoryLocationRenameService.RenameAsync(db, location, newName);

            // يحدّث كائن جلسة الدخول كي تعتمد الاستعلامات التالية الاسم الجديد.
            location.Location = newName;
            location.Date_Modify = DateOnly.FromDateTime(DateTime.Today);
            if (App.location is { } sessionLocation
                && sessionLocation.Branch_ID == location.Branch_ID
                && sessionLocation.Location_ID == location.Location_ID
                && string.Equals(sessionLocation.Location, oldName, StringComparison.Ordinal))
            {
                sessionLocation.Location = newName;
                sessionLocation.Date_Modify = DateOnly.FromDateTime(DateTime.Today);
            }

            LocationNameText.Text = newName;
            LocationEditFlyout.IsOpen = false;
            UiMessages.Show(this, "بيانات الموقع", "تم تحديث تسمية الموقع مع الإبقاء على الموقع وسجلاته.",
                MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessages.Show(this, "تعذّر تعديل الموقع", ex.GetBaseException().Message,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { saving = false; }
    }
    #endregion

    #region إلغاء المسودة وإغلاق النافذة
    // يغلق لوحة التعديل دون حفظ الاسم المكتوب.
    private void CancelEdit_Click(object sender, RoutedEventArgs e) => LocationEditFlyout.IsOpen = false;

    // يتيح Escape إلغاء المسودة أو إغلاق الشاشة، وEnter حفظ التسمية عند فتح اللوحة.
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (LocationEditFlyout.IsOpen) LocationEditFlyout.IsOpen = false;
            else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && LocationEditFlyout.IsOpen)
        {
            Save_Click(sender, e);
            e.Handled = true;
        }
    }

    // يغلق نافذة البيانات دون تغيير الموقع.
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    #endregion
}
