# Inventory_System — مراقبا المنظومة والتطبيق — 2026-12-02

## التنفيذ

- أضيفت شاشة مراقب المنظومة لعرض سجلات `T_Observer` بجدول DevExpress وأعمدة عربية. تشمل المرشحات المستخدم والتاريخ من/إلى ونوع البيانات ونوع العملية وحقل البيانات.
- أضيفت شاشة مراقب التطبيق لقراءة `T_app_moniter` فقط، بمرشحات المستخدم والتاريخ ونوع البيانات والعملية والحقل، وجدول DevExpress بأسماء أعمدة عربية. يظل التطبيق مصدر إدخال سجلاته.
- يسجل اعتراض الحفظ في EF Core عمليات الإدراج والتعديل والحذف لكل حقل تغير، مع المستخدم وسياق الفرع والموقع، ضمن المعاملة نفسها. لا يسجل جدولَي المراقبة لتجنب الدوران. نوع العملية: 1 إدراج، 2 تعديل، 3 حذف.
- سُجلت يدويًا عمليات الحذف التي تتجاوز ChangeTracker في أرشيف المستندات عبر `ExecuteDeleteAsync`، وإعادة تسمية الموقع عبر SQL مباشر. تكتب سجلات الأرشيف قبل الحذف في المعاملة نفسها، ويسجل تغيير الموقع بعد تحديث المفتاح وقبل اعتماد المعاملة.
- أضيفت البطاقتان إلى تبويب الإعدادات وتختصران من الرئيسية: `Ctrl+Alt+O` لمراقب المنظومة و`Ctrl+Alt+A` لمراقب التطبيق. يتطلب الفتح صلاحية إدارة المستخدمين؛ وتقتصر بيانات المنظومة على الفرع والموقع الحاليين، وبيانات التطبيق على الفرع الحالي.

## الملفات

- `Inventory_System/Observers/ObserverMonitorWindow.xaml` و`ObserverMonitorWindow.xaml.cs`
- `Inventory_System/Observers/AppMonitorWindow.xaml` و`AppMonitorWindow.xaml.cs`
- `Inventory_System/dbContext/Cont_maintContext.Observer.cs`
- `Inventory_System/MainWindows/MainWindow.Observers.cs` و`MainWindow.Premises.cs`
- `Inventory_System/Archive/ArchiveStore.cs`
- `Inventory_System/support_Data/InventoryLocationRenameService.cs`

## التحقق والحدود

- اكتمل بناء المشروع عبر `dotnet build Inventory_System/Inventory_System.csproj --no-restore` دون أخطاء. بقيت 156 تحذيرًا في ملفات المشروع.
- لم تُنفذ كتابة على قاعدة البيانات ولم يُختبر اتصالها أو سلوك الشاشات بحساب فعلي.
- مصدر مشروع Android `inv_app` غير موجود ضمن مجلدات العمل التي فُحصت؛ لذلك لم تُعدل شيفرة Android. اعتمدت الشاشة نموذج `T_app_moniter` الموجود في المنظومة.
- يلزم مطابقة قيم `optype` ومعنى `det` مع إصدار `inv_app` الفعلي. استُخدمت القيم 1/2/3 للإدراج والتعديل والحذف.
