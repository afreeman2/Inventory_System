using DevExpress.Xpf.Editors;
using DevExpress.Xpf.Grid;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Runtime.CompilerServices;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using KeyEventHandler = System.Windows.Input.KeyEventHandler;
using RadioButton = System.Windows.Controls.RadioButton;
using RichTextBox = System.Windows.Controls.RichTextBox;
using TextBox = System.Windows.Controls.TextBox;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace Inventory_System.converts;

/// <summary>يوحد انتقال التركيز بمفتاح Enter بعد أن تنفذ الأداة سلوكها الخاص.</summary>
internal static class EnterKeyNavigation
{
    #region تهيئة التنقل العام
    private static bool isInitialized;
    private static readonly ConditionalWeakTable<Window, WindowNavigationState> navigationStates = new();

    // يحتفظ بموضع التركيز عند بداية Enter لمعرفة إن كانت الشاشة قد نقلته بنفسها.
    private sealed class WindowNavigationState
    {
        public UIElement? FocusBeforeEnter { get; set; }
    }

    // يسجل معالجًا مشتركًا على النوافذ كي يعمل التنقل في الواجهات الحالية والجديدة.
    public static void Initialize()
    {
        if (isInitialized) return;
        isInitialized = true;
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(Window_PreviewKeyDown), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.KeyUpEvent,
            new KeyEventHandler(Window_KeyUp), handledEventsToo: true);
    }

    // يسجل الخانة التي بدأت منها الضغطة قبل أن تعالجها أحداث الشاشة أو المحرر.
    private static void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not Window window) return;
        WindowNavigationState state = navigationStates.GetOrCreateValue(window);
        state.FocusBeforeEnter = e.Key == Key.Enter ? Keyboard.FocusedElement as UIElement : null;
    }
    #endregion

    #region معالجة الانتقال بين خانات الإدخال
    // ينقل Enter إلى العنصر التالي بعد انتهاء أحداث الأداة، ويحترم أي انتقال أو أمر نفذته الواجهة.
    private static void Window_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not Window window) return;

        WindowNavigationState state = navigationStates.GetOrCreateValue(window);
        UIElement? focusBeforeEnter = state.FocusBeforeEnter;
        state.FocusBeforeEnter = null;
        if (e.Handled || Keyboard.FocusedElement is not UIElement focused) return;

        // إذا نقلت الشاشة أو المحرر التركيز أثناء KeyDown، فلا نكرر الحركة عند KeyUp.
        if (focusBeforeEnter is not null && !ReferenceEquals(focusBeforeEnter, focused)) return;

        // بعض المحررات تضع التركيز على عنصر داخلي؛ نستخدم الخانة المركبة نفسها حتى نتجاوز أزرار قالبها.
        UIElement navigationStart = FindNavigationControl(focused) ?? focused;
        if (!CanNavigateFrom(navigationStart) || IsInsideGrid(navigationStart) || IsDropDownOpen(navigationStart)) return;

        // حقول النص متعددة الأسطر تستخدم Enter لإضافة سطر، فلا نحوله إلى انتقال.
        if (navigationStart is TextBox { AcceptsReturn: true } || navigationStart is RichTextBox) return;

        // يتجاوز الأزرار والأجزاء الداخلية لقوالب الخانات، ويقف عند أول خانة إدخال تالية.
        if (MoveToNextInput(navigationStart))
            e.Handled = true;
    }

    // يعثر على المحرر المالك للتركيز الداخلي مثل محرر DevExpress أو نص التاريخ.
    private static UIElement? FindNavigationControl(UIElement focused)
    {
        UIElement? simpleInput = null;
        for (DependencyObject? current = focused; current is not null; current = GetParent(current))
        {
            if (current is ComboBox or DatePicker or BaseEdit)
                return (UIElement)current;

            if (simpleInput is null && current is UIElement candidate && IsSimpleInput(candidate))
                simpleInput = candidate;
        }

        return simpleInput;
    }

    // ينقل التركيز إلى خانة تالية، مع حفظ أول عنصر قابل للتركيز كخيار أخير بعد آخر خانة.
    private static bool MoveToNextInput(UIElement start)
    {
        UIElement current = start;
        UIElement? firstFocusable = null;
        var visited = new HashSet<UIElement>();
        var request = new TraversalRequest(FocusNavigationDirection.Next);

        // الحد يمنع الدوران داخل قوالب أو حاويات تكرر مسار التركيز.
        for (int step = 0; step < 64 && current.MoveFocus(request); step++)
        {
            if (Keyboard.FocusedElement is not UIElement next || !visited.Add(next)) break;
            UIElement nextControl = FindNavigationControl(next) ?? next;
            // يتجاوز الأجزاء الداخلية للخانة الحالية قبل تسجيل عنصر الرجوع.
            if (ReferenceEquals(nextControl, start))
            {
                current = next;
                continue;
            }

            firstFocusable ??= next;
            if (IsInsideGrid(nextControl)) break;
            if (CanNavigateFrom(nextControl)) return true;
            current = next;
        }

        // إذا لم تبق خانة إدخال، يرجع إلى أول زر أو عنصر تالٍ ليظل الوصول للإجراءات ممكنًا.
        return firstFocusable is not null && firstFocusable.Focus();
    }

    // يقصر النقل على أدوات الإدخال والاختيار، ويترك الأزرار والأوامر ضمن مسار التنقل العادي.
    private static bool CanNavigateFrom(UIElement element) =>
        IsSimpleInput(element) || element is ComboBox or DatePicker or BaseEdit;

    // يميز أدوات الإدخال البسيطة التي تستقبل قيمة أو اختيارًا من أزرار الإجراءات.
    private static bool IsSimpleInput(UIElement element) =>
        element is TextBoxBase or PasswordBox or CheckBox or RadioButton;

    // يترك Enter مفتوحًا لاختيار عنصر القائمة إذا كانت قائمة المحرر المنبثقة ظاهرة.
    private static bool IsDropDownOpen(UIElement element)
    {
        if (element is ComboBox { IsDropDownOpen: true }) return true;
        if (element is not BaseEdit editor) return false;

        // تختلف تسمية خاصية القائمة المنبثقة بين محررات DevExpress، لذلك تُقرأ دون اقتران بإصدار محدد.
        object? popupOpen = editor.GetType().GetProperty("IsPopupOpen")?.GetValue(editor)
            ?? editor.GetType().GetProperty("IsDropDownOpen")?.GetValue(editor);
        return popupOpen is true;
    }

    // يبقي Enter داخل الجداول لتظل حركة الصفوف وتحرير الخلايا تحت تحكم الجدول نفسه.
    private static bool IsInsideGrid(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = GetParent(current))
            if (current is DataGrid or GridControl) return true;
        return false;
    }

    // يدعم عناصر القوالب المرئية والعناصر ذات الربط المنطقي أثناء فحص الجدول الحاوي.
    private static DependencyObject? GetParent(DependencyObject element) => element switch
    {
        Visual or Visual3D => VisualTreeHelper.GetParent(element),
        _ => LogicalTreeHelper.GetParent(element)
    };
    #endregion
}
