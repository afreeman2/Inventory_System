# Inventory_System — ربط قوالب تقارير حصر الأثاث — 2026-11-30

## التوجيه المعتمد

- قوالب الأثاث الأصلية داخل `D:\0العمل الجديد\Inventory_System\Inventory_System\bin\x64\Debug\net10.0-windows\Reports`، ويُحمّلها التطبيق من مجلد `Reports` بجوار ملف التشغيل.
- تبقى تصاميم ملفات `.repx` الأصلية كما هي، ولا تُستخدم قوالب `Inventory_System/reports/Templates` لهذه الطباعة.

## ما تم ربطه

- شاشة حصر الأثاث: زر طباعة لكل كشف يحمّل `Furniture_Report.repx` مع المقر والتاريخ والوصف وبنود الكشف.
- شاشة تقارير الأثاث: خيارات الطباعة الأربعة تستخدم `Furniture_ge.repx` للكشف الحالي، و`Furniture_all.repx` للتاريخ، و`Furniture_fut.repx` للصنف، و`Furniture_mng.repx` للإدارة أو القسم. عند تفعيل مرشح القسم يُوجّه حقل التجميع إلى القسم وعنوان المجموعة يتبعه.
- تقارير حصر الأثاث للفروع: تستخدم `branch_Furniture_ge.repx`، مع مفاتيح الفرع والمبنى والحصر وأسماء الجهة الإدارية.
- تُحوّل صفوف العرض إلى بيانات التقرير قبل تحميلها في قالب DevExpress؛ لا ينشئ التقرير اتصالًا مستقلًا بقاعدة البيانات.

## الملفات المعدلة

- `Inventory_System/Furniture/FurnitureInventoryWindow.xaml` و`.xaml.cs`
- `Inventory_System/Furniture/FurnitureReportsWindow.xaml` و`.xaml.cs`
- `Inventory_System/Furniture/BranchFurnitureReportsWindow.xaml.cs`
- `Inventory_System/Furniture/FurnitureDataStore.cs`
- `Inventory_System/Furniture/FurnitureModels.cs`
- `Inventory_System/reports/FurnitureInventoryReport.cs`
- `Inventory_System/reports/BranchFurnitureInventoryReport.cs`
- القوالب الستة موجودة في مجلد `Reports` الأصلي ولم يتغير تصميمها.

## التحقق والحدود

- نجح `dotnet build Inventory_System/Inventory_System.csproj --no-restore` دون أخطاء، مع 156 تحذيرًا على مستوى المشروع.
- تحقّق وجود ملفات القوالب الستة في المسار الأصلي. لم تُشغّل المعاينات على قاعدة عمل فعلية، لذا تبقى مراجعة الشكل والبيانات في التشغيل خطوة لاحقة.

## الخطوة التالية

فتح شاشة حصر الأثاث وتقاريرها وتقارير الفروع ببيانات فعلية للتأكد بصريًا من ترتيب المجموعات ومحتوى القوالب.
