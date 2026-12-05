# Inventory_System — استعادة وظائف شاشة أنواع الأثاث القديمة — 2026-11-30

## مرجع المستخدم

- واجهة المصدر القديمة: `D:\01\Maintenance_services-main\Maintenance_services\Furniture_Type.xaml` وما يقابلها من `.xaml.cs`.
- قالب قائمة أنواع الأثاث: `Furniture_list.repx` من مجلد `Reports` الأصلي المعتمد للمشروع.

## ما تم تنفيذه

- أبقي إدخال رمز الصنف وعمود الباركود، وأضيف زر إنشاء باركود جديد للصنف الجاري إدخاله وزرًا لتعبئة الرموز للأنواع التي لا تملك باركود ضمن موقع الدخول.
- يستمر تسلسل الأرقام ببادئة الفرع ويُقرأ أقصى رقم مستخدم على مستوى الفرع، وتُحفظ التعبئة الجماعية داخل معاملة.
- أضيف زر طباعة القائمة من قالب `Furniture_list.repx`، وعمود تحديد للطباعة مع تحديد الأنواع الظاهرة، وعمود لطباعة باركود السطر.
- أضيف طباعة باركود للجميع والمحدد. الملصقات تُبنى عبر DevExpress Code128 دون Syncfusion.
- تبقى معاينات الطباعة داخل `mah:Flyout`، ويُحمّل القالب من `Reports` بجوار ملف التشغيل؛ لم يُنسخ إلى `reports/Templates`.

## الملفات

- `Inventory_System/support_Data/FurnitureTypeWindow.xaml`
- `Inventory_System/support_Data/FurnitureTypeWindow.xaml.cs`
- `Inventory_System/Furniture/FurnitureDataStore.cs`
- `Inventory_System/Furniture/FurnitureModels.cs`
- `Inventory_System/reports/FurnitureTypePrintReport.cs`
- القالب `Furniture_list.repx` في المسار الأصلي.

## التحقق والحدود

- نجح `dotnet build Inventory_System/Inventory_System.csproj --no-restore` دون أخطاء؛ بقيت 156 تحذيرًا على مستوى المشروع.
- تأكد وجود القالب وعدم وجود اعتماد على Syncfusion أو Zen.Barcode في شاشة الأنواع الجديدة. لم تُختبر المعاينات على قاعدة بيانات فعلية أو طابعة فعلية.

## الخطوة التالية

تشغيل شاشة أنواع الأثاث على قاعدة فعلية للتحقق بصريًا من قالب القائمة وملصقات Code128، ثم فحص تسلسل باركود فرع له أنواع متعددة المواقع.
