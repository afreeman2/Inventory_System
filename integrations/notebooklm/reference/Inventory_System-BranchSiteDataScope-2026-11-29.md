# Inventory_System — قصر بيانات المنظومة على الفرع والموقع الحاليين — 2026-11-29

## توجيه المستخدم

تُربط بيانات المنظومة بالفرع الحالي ورقم الموقع الحالي واسم الموقع الحالي؛ لا تظهر بيانات فرع أو موقع آخر في شاشات التشغيل المعتادة. الاستثناء هو تقارير الفروع، إذ تسمح قوائمها بعرض جميع الفروع أو اختيار فرع.

## التعديلات

- قُيّد مصدر جدول المباني المملوكة وقائمة البحث بها بحسب `types` ورقم الفرع ورقم الموقع واسم الموقع في `Inventory_System/viewo_Model/owned_building_viewmodel.cs`.
- قُيّد مصدر اقتراحات المباني المؤجرة بالنطاق نفسه في `Inventory_System/viewo_Model/leased_building_viewmodel.cs`، مع المحافظة على تصفية جدول المؤجرة الموجودة.
- قُيّد تحميل المباني المملوكة والتكرار والتعديل في `Inventory_System/Inventory_Windows/owned_Windows/owned_Building_Window.xaml.cs`، ومنع تعديل سجل خارج المفتاح المركب للجلسة.
- قُيّدت اختيارات المباني في شاشات عقود المقرات والخدمات والتأمين والعدادات المملوكة بالنطاق الحالي. قوائم المؤجرة بقيت مقيدة بنطاق الموقع.
- قُيّدت قوائم شركات وأنواع التأمين والخدمات التي تُحمّلها شاشات التشغيل بالفرع والموقع الحاليين.
- قُيّدت بيانات المستفيدين في شاشة الإدارة وواجهات العقود، ومصادر جدولهم وفحوص التكرار والحذف والتعديل بالمفتاح المركب.
- أضيف `App.ResetBranchScopedCaches()` لمسح قوائم المستفيدين والمباني عند اعتماد موقع الدخول الجديد، منعًا لبقاء عناصر الجلسة السابقة.
- عوملت استعلامات `PremisesData` التي تستخدم `allBranchScope` أو `branchScope` على أنها خاصة بتقارير الفروع؛ لم تُقيد بموقع جلسة المستخدم.

## التحقق

- الأمر: `dotnet build Inventory_System/Inventory_System.csproj --no-restore`.
- النتيجة: نجاح البناء، 0 أخطاء و156 تحذيرًا (تحذيرات المشروع الحالية، منها تكرار using وقيم null المحتملة).
- لم يُنفذ اختبار تشغيل على قاعدة بيانات أو عرض واجهة؛ لم تتوفر جلسة قاعدة البيانات في التحقق الحالي.

## الملفات الأساسية

- `Inventory_System/App.xaml.cs`
- `Inventory_System/MainWindows/login_Window.xaml.cs`
- `Inventory_System/Inventory_Windows/owned_Windows/`
- `Inventory_System/Inventory_Windows/leased_Windows/`
- `Inventory_System/support_Data/benef_window.xaml.cs`
- `Inventory_System/viewo_Model/owned_building_viewmodel.cs`
- `Inventory_System/viewo_Model/leased_building_viewmodel.cs`
- `Inventory_System/viewo_Model/benef_viewomodel.cs`

## الخطوة التالية

اختبار الدخول بفرعين وموقعين على قاعدة فعلية، والتأكد من أن كل القوائم والبيانات التشغيلية تعرض نطاق الجلسة فقط، بينما قوائم تقارير الفروع تعرض الفروع المتاحة. متابعة تدقيق أي شاشة تشغيل متبقية عند اختبارها.
