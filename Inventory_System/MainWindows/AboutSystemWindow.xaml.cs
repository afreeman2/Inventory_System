using System.Windows;
using System.Windows.Input;

namespace Inventory_System.MainWindows;

public partial class AboutSystemWindow : MahApps.Metro.Controls.MetroWindow
{
    #region تهيئة بيانات نافذة التعريف
    // يعرض شعار المؤسسة وإصدار المنظومة مع النص التعريفي وحقوق النشر المعرفة في XAML.
    public AboutSystemWindow()
    {
        InitializeComponent();
        VersionText.Text = MainWindow.DisplayVersion;
    }
    #endregion

    #region إغلاق نافذة التعريف
    // يغلق زر الترويسة النافذة التعريفية دون التأثير في نافذة المنظومة الرئيسية.
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // يسمح بمغادرة نافذة التعريف بمفتاح Escape مع إبقاء بقية المفاتيح لسلوكها الطبيعي.
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
    #endregion
}
