using Inventory_System.Observers;
using Inventory_System.Premises;

namespace Inventory_System.MainWindows;

public partial class MainWindow
{
    #region فتح شاشتي مراقبة عمليات المنظومة والتطبيق
    // يتيح عرض سجلات المراقبة للمستخدم المخول بإدارة حسابات المنظومة.
    private static bool CanViewObservers() => PremisesSection.User?.foruser == true && App.location is not null;

    // يفتح مراقبة تغييرات EF Core ضمن الفرع والموقع الحاليين.
    private void OpenObserverMonitor()
    {
        if (!CanViewObservers()) return;
        new ObserverMonitorWindow { Owner = this }.ShowDialog();
    }

    // يفتح سجل التطبيق للقراءة فقط ويقصره على فرع جلسة الدخول الحالية.
    private void OpenAppMonitor()
    {
        if (!CanViewObservers()) return;
        new AppMonitorWindow { Owner = this }.ShowDialog();
    }
    #endregion
}
