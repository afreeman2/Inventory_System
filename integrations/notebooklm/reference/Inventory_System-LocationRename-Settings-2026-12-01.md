# Inventory_System — تعديل تسمية الموقع من الإعدادات — 2026-12-01

## التغيير

- أضيفت بطاقة «بيانات الموقع» إلى تبويب الإعدادات، وتظهر للحساب ذي صلاحية `forlocation` عند وجود موقع للجلسة.
- تعرض الشاشة الفرع واسم الموقع ورقمه، وتتيح تعديل التسمية فقط عبر لوحة `mah:Flyout` سفلية؛ لا يوجد أمر حذف.
- عند الحفظ تحدّث المعاملة اسم الموقع في كل الجداول التي تحمل مفاتيح `Branch_ID` و`Location_ID` و`Location`، وتعيد تفعيل وفحص القيود، كما تحدّث حقل الموقع النصي في حسابات الفرع.
- تحدّث كائن موقع الجلسة وشارة الموقع أعلى الرئيسية بعد النجاح.
- المسارات: `Inventory_System/support_Data/LocationSettingsWindow.xaml(.cs)`, `Inventory_System/support_Data/InventoryLocationRenameService.cs`, `Inventory_System/MainWindows/MainWindow.Premises.cs`.

## التحقق والحدود

- نجح `dotnet build Inventory_System/Inventory_System.csproj --no-restore -c Debug -p:Platform=x64` دون أخطاء؛ أظهر 156 تحذيرًا قائمًا بالمشروع.
- لم تُشغّل الشاشة على قاعدة بيانات فعلية، ولم يُنفذ تحديث فعلي أو فحص مرئي.
- الخطوة التالية: عرض الواجهة في التطبيق وتجربة إعادة التسمية على نسخة اختبارية من القاعدة للتحقق من قيودها.
