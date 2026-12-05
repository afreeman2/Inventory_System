#nullable enable
using Inventory_System.DatabContext;
using Inventory_System.dbContext;
using Inventory_System.Models;
using Inventory_System.Premises;
using MahApps.Metro.Controls;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Inventory_System.Observers;

public partial class AppMonitorWindow : MetroWindow
{
    #region نماذج العرض ونطاق قاعدة التطبيق
    // يختصر أسماء الأعمدة بأسماء عربية مع إبقاء كل بيانات الجدول ظاهرة.
    private sealed record LookupChoice(object Id, string Name);
    private sealed record AppMonitorRow(DateOnly? OperationDate, string? UserName, string ActionType,
        string? OperationName, string DataName, string? FieldName, string? OldValue, string? NewValue,
        string? RecordDetails, string? DeviceId);

    private readonly int branchId = App.location?.Branch_ID ?? 0;
    private bool loading;

    public AppMonitorWindow()
    {
        InitializeComponent();
    }

    // يستخدم اتصال المنظومة الذي يقرأ منه جدول التطبيق في فرع جلسة الدخول.
    private static Cont_maintContext OpenContext()
    {
        DbContextHelper.InitOptions(App.ConnectionString);
        return new Cont_maintContext(DbContextHelper.Options
            ?? throw new InvalidOperationException("إعداد الاتصال بقاعدة البيانات غير جاهز."));
    }

    // يقصر شاشة التطبيق على سجلات الفرع الجاري دخوله.
    private IQueryable<T_app_moniter> AppMonitorQuery(Cont_maintContext db) => db.T_app_moniters.AsNoTracking()
        .Where(x => x.Branch_ID == branchId);
    #endregion

    #region تحميل قوائم المرشحات
    // يستخرج المستخدمين وأنواع البيانات والحقول من سجل التطبيق نفسه.
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        FitInsideOwner();
        if (branchId == 0)
        {
            StatusText.Text = "لا يوجد فرع صالح لجلسة الدخول الحالية.";
            return;
        }

        loading = true;
        try
        {
            await using var db = OpenContext();
            var users = await AppMonitorQuery(db).Select(x => new { x.us_id, x.user_name })
                .Distinct().OrderBy(x => x.user_name).ToListAsync();
            UserChoice.ItemsSource = new[] { new LookupChoice(string.Empty, "كل المستخدمين") }
                .Concat(users.GroupBy(user => user.us_id).Select(group =>
                {
                    var user = group.First();
                    int filterId = user.us_id ?? -1;
                    string displayName = string.IsNullOrWhiteSpace(user.user_name)
                        ? user.us_id is null ? "مستخدم بلا رقم" : $"مستخدم {user.us_id}"
                        : user.us_id is null ? user.user_name : $"{user.user_name} ({user.us_id})";
                    return new LookupChoice(filterId, displayName);
                }).OrderBy(choice => choice.Name)).ToList();
            UserChoice.SelectedIndex = 0;

            await LoadDataChoicesAsync(db, null);
            await LoadFieldChoicesAsync(db, null);
        }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تحميل سجل التطبيق.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر تحميل مراقب التطبيق",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loading = false; }

        await SearchSafelyAsync();
    }

    // يحد النافذة إلى مساحة مريحة داخل الرئيسية مع احترام تحجيم Windows.
    private void FitInsideOwner()
    {
        double workAreaWidth = SystemParameters.WorkArea.Width;
        double workAreaHeight = SystemParameters.WorkArea.Height;
        double ownerWidth = Owner is { ActualWidth: > 0 } ? Owner.ActualWidth : workAreaWidth;
        double ownerHeight = Owner is { ActualHeight: > 0 } ? Owner.ActualHeight : workAreaHeight;
        MaxWidth = Math.Max(1, Math.Min(ownerWidth, workAreaWidth) * 0.96);
        MaxHeight = Math.Max(1, Math.Min(ownerHeight, workAreaHeight) * 0.92);
        MinWidth = Math.Min(MinWidth, MaxWidth);
        MinHeight = Math.Min(MinHeight, MaxHeight);
        Width = MaxWidth;
        Height = MaxHeight;
        // يعيد تمركز النافذة بعد تقليصها داخل حدود النافذة الرئيسية.
        if (Owner is not null)
        {
            Left = Owner.Left + (ownerWidth - Width) / 2;
            Top = Owner.Top + (ownerHeight - Height) / 2;
        }
    }

    // يعرض قيم نوع البيانات التي أرسلها التطبيق، وغالبًا تمثل شاشة التطبيق.
    private async Task LoadDataChoicesAsync(Cont_maintContext db, string? selectedName)
    {
        var names = await AppMonitorQuery(db).Where(x => x.det != null)
            .Select(x => x.det!).Distinct().OrderBy(x => x).ToListAsync();
        DataChoice.ItemsSource = new[] { new LookupChoice(string.Empty, "كل أنواع البيانات") }
            .Concat(names.Select(name => new LookupChoice(name, name))).ToList();
        DataChoice.SelectedValue = selectedName ?? string.Empty;
    }

    // يخصص مرشح الحقل بحسب الشاشة المختارة إذا كانت قيمة الشاشة متوفرة.
    private async Task LoadFieldChoicesAsync(Cont_maintContext db, string? dataName)
    {
        var query = AppMonitorQuery(db);
        if (!string.IsNullOrWhiteSpace(dataName)) query = query.Where(x => x.det == dataName);
        var names = await query.Where(x => x.fname != null).Select(x => x.fname!)
            .Distinct().OrderBy(x => x).ToListAsync();
        FieldChoice.ItemsSource = new[] { new LookupChoice(string.Empty, "كل الحقول") }
            .Concat(names.Select(name => new LookupChoice(name, name))).ToList();
        FieldChoice.SelectedIndex = 0;
    }

    private async void DataChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || loading) return;
        try
        {
            await using var db = OpenContext();
            await LoadFieldChoicesAsync(db, DataChoice.SelectedValue as string);
        }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر تحميل حقول نوع البيانات المحدد.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر تحميل المرشحات",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    #endregion

    #region البحث في T_app_moniter
    // يطبق المرشحات على سجلات التطبيق دون إضافة أو تعديل بياناتها من المنظومة.
    private async Task SearchAsync()
    {
        if (loading) return;
        loading = true;
        try
        {
            await using var db = OpenContext();
            var query = AppMonitorQuery(db);
            if (UserChoice.SelectedValue is int userId && userId != 0)
                query = userId == -1 ? query.Where(x => x.us_id == null) : query.Where(x => x.us_id == userId);
            if (FromDate.EditValue is DateTime from)
            {
                var date = DateOnly.FromDateTime(from);
                query = query.Where(x => x.opdate >= date);
            }
            if (ToDate.EditValue is DateTime to)
            {
                var date = DateOnly.FromDateTime(to);
                query = query.Where(x => x.opdate <= date);
            }
            if (DataChoice.SelectedValue is string { Length: > 0 } dataName)
                query = query.Where(x => x.det == dataName);
            if (ActionChoice.SelectedValue is not null
                && int.TryParse(Convert.ToString(ActionChoice.SelectedValue, CultureInfo.InvariantCulture), out var actionType))
                query = query.Where(x => x.optype == actionType);
            if (FieldChoice.SelectedValue is string { Length: > 0 } fieldName)
                query = query.Where(x => x.fname == fieldName);

            var records = await query.OrderByDescending(x => x.opdate).ThenByDescending(x => x.ID)
                .Take(5000).Select(x => new
                {
                    x.opdate, x.user_name, x.optype, x.opname, x.det, x.iddet,
                    x.fname, x.oldv, x.newv, x.device_id
                }).ToListAsync();
            AuditGrid.ItemsSource = records.Select(x => new AppMonitorRow(x.opdate, x.user_name,
                ActionName(x.optype), x.opname, x.det ?? "غير محدد", x.fname, x.oldv, x.newv, x.iddet,
                x.device_id)).ToList();
            CountText.Text = $"{records.Count:N0} سجل";
            StatusText.Text = records.Count == 5000
                ? "عُرض أول 5000 سجل من النتائج؛ أضف مرشحات لتحديد المطلوب."
                : "السجلات للقراءة فقط؛ مصدر الإدخال هو تطبيق Android.";
        }
        finally { loading = false; }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchSafelyAsync();

    private async Task SearchSafelyAsync()
    {
        try { await SearchAsync(); }
        catch (Exception ex)
        {
            StatusText.Text = "تعذّر البحث في سجل التطبيق.";
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر البحث في سجل التطبيق",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // يمسح كل المرشحات ويعيد نتائج الفرع الحالي.
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        loading = true;
        try
        {
            UserChoice.SelectedIndex = 0;
            FromDate.EditValue = null;
            ToDate.EditValue = null;
            DataChoice.SelectedIndex = 0;
            ActionChoice.SelectedIndex = 0;
            await using var db = OpenContext();
            await LoadFieldChoicesAsync(db, null);
        }
        catch (Exception ex)
        {
            Inventory_System.Dashboard.UiMessages.Show(this, "تعذّر مسح المرشحات",
                ex.GetBaseException().Message, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { loading = false; }
        await SearchSafelyAsync();
    }

    // يستخدم رمز التطبيق المعروف للعملية، ويحتفظ بوصف العملية المرسل معه.
    private static string ActionName(int? type) => type switch
    {
        1 => "إدراج", 2 => "تعديل", 3 => "حذف", null => "غير محدد", _ => $"عملية {type}"
    };
    #endregion

    #region الإغلاق والتنقل
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // يغلق شاشة المراقبة عند الضغط على Escape.
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
    #endregion
}
