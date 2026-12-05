# Inventory_System — توحيد واجهات وتقارير المباني المؤجرة — 2026-11-28

## توجيه المستخدم

طلب المستخدم تصميم واجهات المقرات المؤجرة على نسق واجهات المملوكة، وإتاحة تقارير المؤجرة بالقوالب نفسها مع اعتماد تسمية «المباني المؤجرة». بيانات الإيجار منفصلة في جداول `T_RentalPremise` و`T_RentalPremises_*`؛ لذلك توجّه الواجهات والاستعلامات إلى جداول الإيجار ولا تخلطها بجداول المملوكة.

## التغييرات

- أضيفت نسخ واجهات المؤجرة تحت `Inventory_System/Inventory_Windows/leased_Windows/` مع نماذجها في `Inventory_System/viewo_Model/leased_*.cs`؛ تستخدم جداول ونماذج الإيجار، وقائمة مواقع مؤجرة منفصلة، مع حصر القوائم بالفرع والموقع الحاليين.
- أضيفت علاقة EF للمقر المؤجر بالموقع على المفتاح المركب داخل `Inventory_System/Models/T_Inventory_Location.Rental.cs` و`Inventory_System/Models/T_RentalPremise.Location.cs` و`Inventory_System/dbContext/Cont_maintContext.cs`، دون تعديل مخطط قاعدة البيانات.
- رُبطت عمليات المباني المؤجرة والتقارير بها في `Inventory_System/MainWindows/MainWindow.Premises.cs`، مع صلاحيات النوع المؤجر.
- أصبحت شاشات تقارير العقود والمياه والكهرباء والهاتف والتأمين والخدمات تقبل نوع المقر وتستعلم من جداول الإيجار للمؤجرة. تعيد استخدام قوالب `reports/Templates/owned_*.repx` نفسها و`DocumentPreviewControl` نفسه، وتحوّل عبارة القالب من «المملوكة» إلى «المؤجرة».
- يستمر حساب دين العدادات حسب أحدث فاتورة فقط لكل مقر وعداد، لا بجمع الديون السابقة.

## الملفات والمحاور

- `Inventory_System/Premises/PremisesData.cs`
- `Inventory_System/Premises/Owned*ReportWindow.xaml` و`.xaml.cs` (المشتركة للمملوكة والمؤجرة)
- `Inventory_System/reports/PremisesReportLabels.cs`
- `Inventory_System/Inventory_Windows/leased_Windows/`
- `Inventory_System/viewo_Model/leased_*.cs`
- `Inventory_System/MainWindows/MainWindow.Premises.cs`
- `Inventory_System/dbContext/Cont_maintContext.cs`

## التحقق وحدوده

- نجح `dotnet build Inventory_System/Inventory_System.csproj --no-restore -p:EnableWindowsTargeting=true -v:q`: صفر أخطاء و158 تحذيرًا (يتضمن المشروع تحذيرات قائمة وتكررت تحذيرات مع نسخ الشاشات).
- شُغّلت النسخة المبنية وظهرت نافذة تسجيل الدخول، ما يثبت تحميل التطبيق. لم تُدخل بيانات دخول، لذلك لم تُختبر قراءة قاعدة البيانات أو عمليات إضافة/تعديل/حذف أو معاينة تقرير على بيانات فعلية.
- لا تتوفر في هذه المرحلة مراجعة مرئية لشاشات المؤجرة بعد تسجيل الدخول.

## الخطوة التالية

بعد تسجيل الدخول ببيئة المنظومة، مراجعة شاشة المباني المؤجرة وشاشة كل نوع سجل، ثم التحقق على بيانات فعلية من إضافة وتعديل وحذف سجل تجريبي، وفتح القوالب الستة والتأكد من ظهور الاسم «المؤجرة» والموقع والتواقيع المطلوبة.

## متابعة 2026-11-28 — إبقاء قائمة الأقسام مفتوحة

- طلب المستخدم أن تبقى لوحة «حصر المقرات المؤجرة» مفتوحة بعد اختيار قسم.
- عُدّل `Inventory_System/MainWindows/MainWindow.Premises.cs` ليُبقي لوحة الأقسام مفتوحة خلف الشاشة التي تُفتح حواريًا؛ عند إغلاق الشاشة يمكن اختيار قسم آخر مباشرة.
- تحقق البناء بعد التعديل: صفر أخطاء و158 تحذيرًا. لم يُختبر هذا السلوك تفاعليًا بعد تسجيل الدخول.
