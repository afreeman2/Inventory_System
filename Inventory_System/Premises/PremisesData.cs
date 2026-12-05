using Inventory_System.dbContext;
using Inventory_System.DatabContext;
using Inventory_System.Models;
using Inventory_System.support_Data;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Globalization;
using System.Collections.Concurrent;

namespace Inventory_System.Premises;

internal sealed class PremisesData(Func<Cont_maintContext> createContext, T_Location? scopeOverride = null,
    bool allBranchScope = false, bool branchScope = false)
{
    #region نطاق تقارير الفرع
    // يفرّق بين عرض جميع الفروع، وفرع واحد بكل مواقعه، وموقع الجلسة المعتاد.
    private static readonly ConcurrentDictionary<int, string> BranchNames = new();
    internal bool IsBranchReportScope => scopeOverride is not null || allBranchScope;
    // يحدد الاستثناء المسموح له باستعراض نطاق فرع آخر أو جميع الفروع.
    internal static bool CanAccessBranchReports => PremisesSection.User?.branch_report == true
        && App.location?.Branch_ID == 21;

    // يسمح لصلاحية تقارير الفروع باستخدام واجهات التقارير نفسها داخل النطاق المختار.
    internal bool CanViewReport(PremisesKind kind) => IsBranchReportScope
        ? CanAccessBranchReports
        : PremisesSection.CanReport(kind);

    // يسمح لشاشة تقارير الفروع بإنشاء مصدر بيانات معزول دون تغيير فرع جلسة الدخول.
    internal static string GetBranchName(int branchId) => BranchNames.TryGetValue(branchId, out var name)
        ? name : App.Branch_Name ?? string.Empty;

    internal async Task<List<T_Branch>> LoadBranchesAsync(CancellationToken token)
    {
        await using var db = createContext();
        var query = db.T_Branches.AsNoTracking();
        if (!CanAccessBranchReports)
        {
            int? currentBranchId = App.location?.Branch_ID;
            query = currentBranchId.HasValue
                ? query.Where(branch => branch.Branch_ID == currentBranchId.Value)
                : query.Where(_ => false);
        }
        var branches = await query.OrderBy(branch => branch.Branch).ToListAsync(token);
        foreach (var branch in branches) BranchNames[branch.Branch_ID] = branch.Branch;
        return branches;
    }

    // يختار أول موقع للفرع المطلوب مع تفضيل موقع الحساب إذا كان ضمن الفرع نفسه.
    internal async Task<T_Location?> LoadBranchLocationAsync(int branchId, CancellationToken token)
    {
        await using var db = createContext();
        var query = db.T_Locations.AsNoTracking().Include(location => location.Branch)
            .Where(location => location.Branch_ID == branchId).OrderBy(location => location.Location_ID);
        var selectedLocation = App.location?.Branch_ID == branchId ? App.location.Location : null;
        var location = selectedLocation is null ? null
            : await query.FirstOrDefaultAsync(item => item.Location == selectedLocation, token);
        location ??= await query.FirstOrDefaultAsync(token);
        if (location?.Branch is not null) BranchNames[branchId] = location.Branch.Branch;
        return location;
    }

    // ينشئ نطاقًا مستقلاً للتقرير كله أو لفرع واحد دون تغيير موقع جلسة الدخول.
    internal static async Task<PremisesData?> CreateBranchReportScopeAsync(int? branchId, CancellationToken token)
    {
        if (!CanAccessBranchReports) return null;
        if (branchId is null) return new PremisesData(CreateContext, allBranchScope: true);
        var lookup = new PremisesData(CreateContext);
        var scope = await lookup.LoadBranchLocationAsync(branchId.Value, token);
        return scope is null ? null : new PremisesData(CreateContext, scope, branchScope: true);
    }
    #endregion

    // يوحّد عرض أرقام الإحصائية مع التقارير السابقة مع حفظ الكسور ذات الدلالة.
    internal static string FormatStatisticsAmount(decimal value) =>
        value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

    #region بيانات الجهة وسجل المقرات
    // يفصل الموقع الإداري للمنظومة عن المقر المسجّل، ويصون الأجزاء الأربعة من مفتاحه.
    internal static Cont_maintContext CreateContext() => new(DbContextHelper.Options
        ?? throw new InvalidOperationException("تعذّر تهيئة اتصال قاعدة بيانات حصر المقرات."));

    private async Task<T_Location> GetScopeAsync(Cont_maintContext db, CancellationToken token)
    {
        // يستخدم نطاق الفرع المختار في شاشة تقارير الفروع دون المساس بفرع الجلسة.
        if (scopeOverride is not null) return scopeOverride;
        // يعيد موقعًا مرجعيًا فقط للشاشات التي تقرأ جميع الفروع؛ استعلامات هذه الشاشة لا تقيد به النتائج.
        if (allBranchScope || branchScope)
            return await db.T_Locations.AsNoTracking().Include(location => location.Branch)
                .OrderBy(location => location.Branch_ID).ThenBy(location => location.Location_ID)
                .FirstOrDefaultAsync(token)
                ?? throw new InvalidOperationException("لا توجد مواقع إدارية معرفة للفروع.");
        if (App.location is { } location)
            return location;

        // تتبع المنظومة الأصلية الفرع النشط وأول موقع إداري معرّف له عند غياب موقع الجلسة.
        return await (from site in db.T_Locations.AsNoTracking()
                      join branch in db.T_Branches on site.Branch_ID equals branch.Branch_ID
                      where branch.st == true
                      orderby branch.Branch_ID, site.Location_ID, site.Location
                      select site).FirstOrDefaultAsync(token)
            ?? throw new InvalidOperationException("لم يُعرّف موقع إداري للفرع النشط.");
    }

    private IQueryable<T_Inventory_Location> Locations(Cont_maintContext db, T_Location scope, PremisesKind kind) =>
        allBranchScope
            ? db.T_Inventory_Locations.Where(p => p.types == (int)kind)
            : branchScope
                ? db.T_Inventory_Locations.Where(p => p.types == (int)kind && p.Branch_ID == scope.Branch_ID)
                : db.T_Inventory_Locations.Where(p => p.types == (int)kind && p.Branch_ID == scope.Branch_ID
                    && (branchScope || (p.Location_ID == scope.Location_ID && p.Location == scope.Location)));

    internal async Task<List<T_Inventory_Location>> LoadLocationsAsync(PremisesKind kind, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        return await Locations(db, scope, kind).AsNoTracking().OrderBy(p => p.Branch_ID)
            .ThenBy(p => p.In_Location_ID).ToListAsync(token);
    }

    #region قوائم تقارير التأمين
    // يحمل خيارات الشركة أو النوع بنفس نطاق الفرع والموقع المستخدم في بيانات التأمين.
    internal async Task<List<ServiceLookupEntry>> LoadOwnedInsuranceLookupAsync(bool isType, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        if (allBranchScope)
            return isType
                ? await db.T_instu_Types.AsNoTracking().OrderBy(x => x.instu_Type)
                    .Select(x => new ServiceLookupEntry(x.instu_Type_ID, x.instu_Type)).ToListAsync(token)
                : await db.T_insu_Compnies.AsNoTracking().OrderBy(x => x.insu_Compny)
                    .Select(x => new ServiceLookupEntry(x.insu_Compny_ID, x.insu_Compny!)).ToListAsync(token);
        if (branchScope)
            return isType
                ? await db.T_instu_Types.AsNoTracking().Where(x => x.Branch_ID == scope.Branch_ID)
                    .OrderBy(x => x.instu_Type).Select(x => new ServiceLookupEntry(x.instu_Type_ID, x.instu_Type)).ToListAsync(token)
                : await db.T_insu_Compnies.AsNoTracking().Where(x => x.Branch_ID == scope.Branch_ID)
                    .OrderBy(x => x.insu_Compny).Select(x => new ServiceLookupEntry(x.insu_Compny_ID, x.insu_Compny!)).ToListAsync(token);
        return await InsuranceLookupStore.LoadAsync(db,
            new ServiceScope(scope.Branch_ID, scope.Location_ID, scope.Location), isType);
    }
    #endregion

    #region قوائم تقارير عقود شركات الخدمات
    // يحمل شركة الخدمات أو نوع التعاقد ضمن نطاق الفرع والموقع الإداري الحاليين.
    internal async Task<List<ServiceLookupEntry>> LoadOwnedServiceLookupAsync(bool isType, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        if (allBranchScope)
            return isType
                ? await db.T_Sevice_Compny_Types.AsNoTracking().OrderBy(x => x.Sevice_Compny_Type)
                    .Select(x => new ServiceLookupEntry(x.Sevice_Compny_Type_ID, x.Sevice_Compny_Type)).ToListAsync(token)
                : await db.T_Service_Compnies.AsNoTracking().OrderBy(x => x.Service_Compny)
                    .Select(x => new ServiceLookupEntry(x.Service_Compny_ID, x.Service_Compny!)).ToListAsync(token);
        if (branchScope)
            return isType
                ? await db.T_Sevice_Compny_Types.AsNoTracking().Where(x => x.Branch_ID == scope.Branch_ID)
                    .OrderBy(x => x.Sevice_Compny_Type).Select(x => new ServiceLookupEntry(x.Sevice_Compny_Type_ID, x.Sevice_Compny_Type)).ToListAsync(token)
                : await db.T_Service_Compnies.AsNoTracking().Where(x => x.Branch_ID == scope.Branch_ID)
                    .OrderBy(x => x.Service_Compny).Select(x => new ServiceLookupEntry(x.Service_Compny_ID, x.Service_Compny!)).ToListAsync(token);
        return await ServiceLookupStore.LoadAsync(db,
            new ServiceScope(scope.Branch_ID, scope.Location_ID, scope.Location), isType);
    }
    #endregion

    internal async Task<bool> SaveLocationAsync(PremisesKind kind, T_Inventory_Location? original,
        string name, string address, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        // تمنع المعاملة إدراج اسم مكرر أثناء الحفظ المتزامن وتربط المقر بسجل الملكية أو الإيجار دفعة واحدة.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var locations = Locations(db, scope, kind);
        string normalizedName = NormalizeName(name);
        int? originalId = original?.In_Location_ID;
        var otherNames = await locations.Where(p => p.In_Location_ID != originalId)
            .Select(p => p.In_Location).ToListAsync(token);
        if (otherNames.Any(other => NormalizeName(other) == normalizedName))
            return false;

        var record = original is null
            ? new T_Inventory_Location
            {
                Branch_ID = scope.Branch_ID, Location_ID = scope.Location_ID, Location = scope.Location, types = (int)kind
            }
            : await locations.SingleOrDefaultAsync(p => p.In_Location_ID == original.In_Location_ID
                && p.Branch_ID == original.Branch_ID && p.Location_ID == original.Location_ID
                && p.Location == original.Location, token)
                ?? throw new InvalidOperationException("تعذّر العثور على المقر. حدّث القائمة ثم أعد المحاولة.");

        record.In_Location = name;
        record.Address = address;
        if (original is null)
        {
            db.T_Inventory_Locations.Add(record);
            await db.SaveChangesAsync(token);
            var today = DateOnly.FromDateTime(DateTime.Today);
            // رقم المقر المولّد يُخزّن كمرجع في الجدول الموافق لنوع الحصر.
            if (kind == PremisesKind.Owned)
                db.T_OwnedPremises.Add(new T_OwnedPremise
                {
                    Branch_ID = record.Branch_ID, Location_ID = record.Location_ID, Location = record.Location,
                    In_Location_ID = record.In_Location_ID, Date_Modify = today
                });
            else
                db.T_RentalPremises.Add(new T_RentalPremise
                {
                    Branch_ID = record.Branch_ID, Location_ID = record.Location_ID, Location = record.Location,
                    In_Location_ID = record.In_Location_ID, Date_Modify = today
                });
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }

    // تُقارن الصيغ العربية التي كان المصدر يعاملها كاسم واحد، مع إبقاء الكتابة الأصلية عند الحفظ.
    private static string NormalizeName(string name) =>
        name.Trim().Replace('أ', 'ا').Replace('إ', 'ا').Replace('ة', 'ه').Replace('ى', 'ي');
    #endregion

    #region تفاصيل الفواتير والعقود وأرقام الهواتف
    // تُمثّل كل فئة سجلاتها بالأعمدة المشتركة، ويُربط رقم المقر بالفرع والموقع لمنع خلط السجلات.
    internal sealed record Detail(string? Reference, string? Description, DateOnly? Date, decimal? Value);
    internal sealed record OwnedContractReportRow(long Id, int BuildingId, string Premise, DateOnly Date,
        string Beneficiary, string Contract, string Address, int BranchId, string CurrentBeneficiary)
    {
        // ينسق التاريخ بصيغة واضحة للشاشة والطباعة.
        public string DateText => Date.ToString("dd-MM-yyyy");

        // يطابق مسميات التقرير الإدارية المسجلة في كيان المقر حسب الفرع.
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string UnitName => T_OwnedPremise.GetOrganizationNames(BranchId).Unit;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;

        // اسم الفرع قيمة جلسة ثابتة لجميع العقود التي تعرضها هذه الشاشة.
        public string BranchName => GetBranchName(BranchId);
    }

    // يجمع عقود المبنى الواحد لعرضه كسطر رئيسي مع جدول تفاصيل مستقل أسفله.
    internal sealed record OwnedContractBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedContractReportRow> Contracts)
    {
        public string BranchName { get; init; } = string.Empty;
        // يعرض عدد العقود في رأس مجموعة المبنى.
        public int ContractCount => Contracts.Count;
    }

    // يمثل كل فاتورة مياه بصف مستقل، ويضيف مستفيد المبنى الحالي لرأس القالب مع فصل الدين عن قيمة الفاتورة.
    internal sealed record OwnedWaterReportRow(long Id, long PremiseId, int BuildingId, string Premise,
        string Address, int BranchId, long MeterNumber, decimal? CurrentReading, decimal InvoiceAmount,
        decimal DebtValue, string InvoiceNumber, DateOnly InvoiceDate, DateOnly FromDate, DateOnly ToDate,
        string CurrentBeneficiary,
        decimal LatestDebtContribution = 0)
    {
        #region تنسيق القيم الرقمية للطباعة
        // تعرض الحقول النصية أرقام التفاصيل جاهزة حتى لا يعيد القالب فرض ثلاث خانات عشرية على الأعداد الصحيحة.
        private static string FormatReportNumber(decimal value) =>
            value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

        public string InvoiceAmountText => FormatReportNumber(InvoiceAmount);
        public string DebtValueText => FormatReportNumber(DebtValue);
        public string CurrentReadingText => CurrentReading is decimal value ? FormatReportNumber(value) : string.Empty;
        #endregion

        // توحّد صيغ التاريخ في الجدول والقوالب الثلاثة.
        public string DateText => InvoiceDate.ToString("dd-MM-yyyy");
        public string FromDateText => FromDate.ToString("dd-MM-yyyy");
        public string ToDateText => ToDate.ToString("dd-MM-yyyy");
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;
        public string BranchName => GetBranchName(BranchId);
        // تفاصيل فاتورة المياه لا تحفظ مستفيدًا؛ رأس القالب يستخدم CurrentBeneficiary المحسوب من أحدث عقد.
        public string Beneficiary => string.Empty;
    }

    // يضع فواتير كل مبنى في مجموعة مستقلة لتظهر التفاصيل ورؤوسها أسفل اسم المبنى.
    internal sealed record OwnedWaterBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedWaterReportRow> Invoices)
    {
        public string BranchName { get; init; } = string.Empty;
        public int InvoiceCount => Invoices.Count;
    }

    #region صفوف تقارير فواتير الكهرباء
    // يهيئ بيانات فاتورة الكهرباء وأسماء العرض المسطحة، ومنها مستفيد المبنى الحالي لرأس القالب.
    internal sealed record OwnedPowerReportRow(long Id, long PremiseId, int BuildingId, string Premise,
        string Address, int BranchId, long MeterNumber, decimal? CurrentReading, decimal InvoiceAmount,
        decimal DebtValue, string InvoiceNumber, DateOnly InvoiceDate, DateOnly FromDate, DateOnly ToDate,
        string CurrentBeneficiary,
        decimal LatestDebtContribution = 0)
    {
        // تفصل نصوص الطباعة عن الحقول الرقمية حتى تبقى حسابات الإجمالي دقيقة.
        private static string FormatReportNumber(decimal value) =>
            value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

        public string InvoiceAmountText => FormatReportNumber(InvoiceAmount);
        public string DebtValueText => FormatReportNumber(DebtValue);
        public string CurrentReadingText => CurrentReading is decimal value ? FormatReportNumber(value) : string.Empty;
        public string DateText => InvoiceDate.ToString("dd-MM-yyyy");
        public string FromDateText => FromDate.ToString("dd-MM-yyyy");
        public string ToDateText => ToDate.ToString("dd-MM-yyyy");
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;
        public string BranchName => GetBranchName(BranchId);
        // تفاصيل فاتورة الكهرباء لا تحفظ مستفيدًا؛ رأس القالب يستخدم CurrentBeneficiary المحسوب من أحدث عقد.
        public string Beneficiary => string.Empty;
    }

    // يجمع فواتير الكهرباء تحت المبنى نفسه في الجدول وقالب الطباعة.
    internal sealed record OwnedPowerBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedPowerReportRow> Invoices)
    {
        public string BranchName { get; init; } = string.Empty;
        public int InvoiceCount => Invoices.Count;
    }
    #endregion

    #region صفوف تقارير فواتير الهاتف للمباني المملوكة
    // يجهز بيانات فاتورة الهاتف ومستفيدها التفصيلي، مع مستفيد المبنى الحالي لرأس قوالب الطباعة.
    internal sealed record OwnedPhoneReportRow(long Id, long PremiseId, int BuildingId, string Premise,
        string Address, int BranchId, string PhoneNumber, string Beneficiary, decimal InvoiceAmount,
        decimal DebtValue, string InvoiceNumber, DateOnly InvoiceDate, DateOnly FromDate, DateOnly ToDate,
        string CurrentBeneficiary,
        decimal LatestDebtContribution = 0)
    {
        private static string FormatReportNumber(decimal value) =>
            value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

        public string InvoiceAmountText => FormatReportNumber(InvoiceAmount);
        public string DebtValueText => FormatReportNumber(DebtValue);
        public string DateText => InvoiceDate.ToString("dd-MM-yyyy");
        public string FromDateText => FromDate.ToString("dd-MM-yyyy");
        public string ToDateText => ToDate.ToString("dd-MM-yyyy");
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;
        public string BranchName => GetBranchName(BranchId);
    }

    // يجمع فواتير كل مبنى في صف رئيسي وتفاصيل مستقلة أسفله.
    internal sealed record OwnedPhoneBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedPhoneReportRow> Invoices)
    {
        public string BranchName { get; init; } = string.Empty;
        public int InvoiceCount => Invoices.Count;
    }
    #endregion

    #region صفوف تقارير عقود التأمين للمباني المملوكة
    // يسطّح العقد وأسماء المبنى والشركة والنوع لتستخدمها الشاشة وقوالب الطباعة دون ربط مباشر بالكيانات.
    internal sealed record OwnedInsuranceReportRow(long Id, long PremiseId, int BuildingId, string Premise,
        string Address, int BranchId, int InsuranceCompanyId, string InsuranceCompany, int InsuranceTypeId,
        string InsuranceType, decimal InsuranceValue, DateOnly DateInput, DateOnly FromDate, DateOnly ToDate,
        string Beneficiary)
    {
        // تستخدم ترويسة التقرير أحدث مستفيد للمبنى كما يحسبه استعلام التقرير.
        public string CurrentBeneficiary => Beneficiary;

        private static string FormatReportNumber(decimal value) =>
            value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

        public string InsuranceValueText => FormatReportNumber(InsuranceValue);
        public string DateText => DateInput.ToString("dd-MM-yyyy");
        public string FromDateText => FromDate.ToString("dd-MM-yyyy");
        public string ToDateText => ToDate.ToString("dd-MM-yyyy");
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;
        public string BranchName => GetBranchName(BranchId);
    }

    // يجمع عقود المبنى في صف رئيسي قابل للفتح، وتظهر العقود بتفاصيله أسفل الاسم.
    internal sealed record OwnedInsuranceBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedInsuranceReportRow> Contracts)
    {
        public string BranchName { get; init; } = string.Empty;
        public int ContractCount => Contracts.Count;
    }
    #endregion

    #region صفوف تقارير عقود شركات الخدمات للمباني المملوكة
    // يسطح بيانات عقد الخدمة وأسماء المبنى والشركة والنوع للشاشة وقوالب التقارير.
    internal sealed record OwnedServiceReportRow(long Id, long PremiseId, int BuildingId, string Premise,
        string Address, int BranchId, int ServiceCompanyId, string ServiceCompany, int ContractTypeId,
        string ContractType, string ContractNumber, decimal ContractValue, DateOnly DateInput,
        DateOnly FromDate, DateOnly ToDate, string Beneficiary)
    {
        // تعرض الترويسة مستفيد المبنى الحالي مع إبقاء تفاصيل كل عقد كما هي.
        public string CurrentBeneficiary => Beneficiary;

        private static string FormatReportNumber(decimal value) =>
            value.ToString(decimal.Truncate(value) == value ? "#,##0" : "#,##0.000", CultureInfo.InvariantCulture);

        public string ContractValueText => FormatReportNumber(ContractValue);
        public string DateText => DateInput.ToString("dd-MM-yyyy");
        public string FromDateText => FromDate.ToString("dd-MM-yyyy");
        public string ToDateText => ToDate.ToString("dd-MM-yyyy");
        public string DepartmentName => T_OwnedPremise.GetOrganizationNames(BranchId).Department;
        public string DepartmentHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).depuser;
        public string UnitHead => T_OwnedPremise.GetOrganizationNamesuser(BranchId).Unituser;
        public string BranchName => GetBranchName(BranchId);
    }

    // يعرض عدد عقود كل مبنى في الصف الرئيسي وتفاصيلها في الجدول المنبثق أسفله.
    internal sealed record OwnedServiceBuildingGroup(int BuildingId, string Name,
        IReadOnlyList<OwnedServiceReportRow> Contracts)
    {
        public string BranchName { get; init; } = string.Empty;
        public int ContractCount => Contracts.Count;
    }
    #endregion

    internal async Task<List<Detail>> LoadDetailsAsync(PremisesKind kind, PremisesRegister register,
        T_Inventory_Location selected, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        if (!await Locations(db, scope, kind).AnyAsync(p => p.In_Location_ID == selected.In_Location_ID
            && p.Branch_ID == selected.Branch_ID && p.Location_ID == selected.Location_ID && p.Location == selected.Location, token))
            return [];

        if (register == PremisesRegister.PhoneNumbers)
        {
            return await (from document in db.T_Phones_Buildings
                          join phone in db.T_Sub_PHones_Buildings
                              on new { Doc = document.ID, document.Branch_ID, document.Location_ID, document.Location }
                              equals new { Doc = phone.DOC_ID, phone.Branch_ID, phone.Location_ID, phone.Location }
                          where document.Build_ID == selected.In_Location_ID && document.types == (int)kind
                              && document.Branch_ID == scope.Branch_ID && (branchScope || (document.Location_ID == scope.Location_ID && document.Location == scope.Location))
                          orderby document.Doc_Date descending, phone.ID
                          select new Detail(phone.Phone, phone.nameuser, document.Doc_Date, null)).ToListAsync(token);
        }

        var premiseIds = kind == PremisesKind.Owned
            ? db.T_OwnedPremises.Where(p => p.In_Location_ID == selected.In_Location_ID
                && p.Branch_ID == scope.Branch_ID && (branchScope || (p.Location_ID == scope.Location_ID && p.Location == scope.Location)))
                .Select(p => p.RentalPremises_ID)
            : db.T_RentalPremises.Where(p => p.In_Location_ID == selected.In_Location_ID
                && p.Branch_ID == scope.Branch_ID && (branchScope || (p.Location_ID == scope.Location_ID && p.Location == scope.Location)))
                .Select(p => p.RentalPremises_ID);

        var rows = (kind, register) switch
        {
            (PremisesKind.Owned, PremisesRegister.Power) => Records(db.T_OwnedPremises_Powers)
                .Select(p => new Detail(p.Power_inv, p.R_power.ToString(), p.Date_Input, p.R_powerVal)),
            (PremisesKind.Rented, PremisesRegister.Power) => Records(db.T_RentalPremises_Powers)
                .Select(p => new Detail(p.Power_inv, p.R_power.ToString(), p.Date_Input, p.R_powerVal)),
            (PremisesKind.Owned, PremisesRegister.Water) => Records(db.T_OwnedPremises_Waters)
                .Select(p => new Detail(p.Water_inv, p.R_Water.ToString(), p.Date_Input, p.R_WaterVal)),
            (PremisesKind.Rented, PremisesRegister.Water) => Records(db.T_RentalPremises_Waters)
                .Select(p => new Detail(p.Water_inv, p.R_Water.ToString(), p.Date_Input, p.R_WaterVal)),
            (PremisesKind.Owned, PremisesRegister.PhoneBills) => Records(db.T_OwnedPremises_Phones)
                .Select(p => new Detail(p.phone_inv, p.V_Phone, p.Date_Input, p.Phone_Value)),
            (PremisesKind.Rented, PremisesRegister.PhoneBills) => Records(db.T_RentalPremises_Phones)
                .Select(p => new Detail(p.phone_inv, p.V_Phone, p.Date_Input, p.Phone_Value)),
            (PremisesKind.Owned, PremisesRegister.Insurance) => Records(db.T_OwnedPremises_Insucs)
                .Select(p => new Detail(p.INS_TYPE_ID.ToString(), p.insu_Compny_ID.ToString(), p.Date_Input, p.INS_Value)),
            (PremisesKind.Rented, PremisesRegister.Insurance) => Records(db.T_RentalPremises_Insucs)
                .Select(p => new Detail(p.INS_TYPE_ID.ToString(), p.insu_Compny_ID.ToString(), p.Date_Input, p.INS_Value)),
            (PremisesKind.Owned, PremisesRegister.Services) => Records(db.T_OwnedPremises_Serivecs)
                .Select(p => new Detail(p.Contrect_ID, p.Service_Compny_ID.ToString(), p.Date_Input, p.INS_Value)),
            (PremisesKind.Rented, PremisesRegister.Services) => Records(db.T_RentalPremises_Serivecs)
                .Select(p => new Detail(p.Contrect_ID, p.Service_Compny_ID.ToString(), p.Date_Input, p.INS_Value)),
            (PremisesKind.Owned, PremisesRegister.Contracts) => Records(db.T_OwnedPremises_Contrects)
                .Select(p => new Detail(p.ID.ToString(), p.Cont_data, p.Cont_date, null)),
            (PremisesKind.Rented, PremisesRegister.Contracts) => Records(db.T_RentalPremises_Contrects)
                .Select(p => new Detail(p.ID.ToString(), p.Cont_data, p.Cont_date, null)),
            _ => throw new ArgumentOutOfRangeException(nameof(register))
        };
        // يأخذ جدول العرض السجلات مرتبة تنازليًا بحسب معرّفها.
        return await rows.ToListAsync(token);

        IQueryable<T> Records<T>(DbSet<T> set) where T : class => set.AsNoTracking().Where(p =>
            EF.Property<int>(p, "Branch_ID") == scope.Branch_ID
            && EF.Property<int>(p, "Location_ID") == scope.Location_ID
            && EF.Property<string>(p, "Location") == scope.Location
            && premiseIds.Contains(EF.Property<long>(p, "RentalPremises_ID"))).OrderByDescending(p => EF.Property<long>(p, "ID"));
    }
    #endregion

    #region بيانات شاشة تقرير عقود المقرات المملوكة
    // يجلب المستفيدين المتاحين ضمن موقع الدخول نفسه الذي تُحمّل منه العقود.
    internal async Task<List<T_Benef>> LoadOwnedContractBeneficiariesAsync(CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_Benefs.AsNoTracking();
        if (!allBranchScope)
            query = query.Where(item => item.Branch_ID == scope.Branch_ID && (branchScope || (item.Location_ID == scope.Location_ID && item.Location == scope.Location)));
        return await query.OrderBy(item => item.Benef).ToListAsync(token);
    }

    // يبحث في عقود المقر المختار ويطبق فقط مرشحات التاريخ والمستفيد المفعلة في الشاشة.
    internal async Task<List<OwnedContractReportRow>> SearchOwnedContractsAsync(PremisesKind kind, T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, T_Benef? selectedBeneficiary, CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedContractsAsync(selected, from, to, selectedBeneficiary, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Contrects.AsNoTracking()
            .Where(contract => contract.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));
        // اختيار مبنى يضيّق النتائج، وتركه فارغًا يعرض عقود جميع المباني ضمن مجموعات مستقلة.
        if (selected is not null)
            query = query.Where(contract => contract.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && contract.T_OwnedPremise.Location_ID == selected.Location_ID
                && contract.T_OwnedPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Cont_date >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Cont_date <= to.Value);
        if (selectedBeneficiary is not null) query = query.Where(contract => contract.Benef_ID == selectedBeneficiary.Benef_ID
            && contract.Branch_ID == selectedBeneficiary.Branch_ID && contract.Location_ID == selectedBeneficiary.Location_ID
            && contract.Location == selectedBeneficiary.Location);

        return await query.OrderBy(contract => contract.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenByDescending(contract => contract.Cont_date).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedContractReportRow(contract.ID,
                contract.T_OwnedPremise.In_Location_ID ?? 0,
                contract.T_OwnedPremise.T_Inventory_Location.In_Location,
                contract.Cont_date, contract.T_Benef.Benef, contract.Cont_data,
                contract.T_OwnedPremise.Address, contract.T_OwnedPremise.Branch_ID,
                contract.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion

    #region بيانات شاشة تقارير فواتير المياه للمقرات المملوكة
    // يجلب فواتير نطاق المستخدم ويضيف مستفيد أحدث عقد للمبنى، ثم يحدد أحدث دين لكل عداد قبل مرشح التاريخ.
    internal async Task<List<OwnedWaterReportRow>> SearchOwnedWaterInvoicesAsync(PremisesKind kind, T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, long? meterNumber, CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedWaterInvoicesAsync(selected, from, to, meterNumber, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Waters.AsNoTracking()
            .Where(invoice => invoice.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // خيار المبنى يضيّق التقرير عند تفعيله، بينما الفراغ يجلب كل المباني المملوكة في موقع المستخدم.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && invoice.T_OwnedPremise.Location_ID == selected.Location_ID
                && invoice.T_OwnedPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenBy(invoice => invoice.R_Water).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedWaterReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_OwnedPremise.In_Location_ID!.Value,
                invoice.T_OwnedPremise.T_Inventory_Location.In_Location,
                invoice.T_OwnedPremise.T_Inventory_Location.Address,
                invoice.Branch_ID, invoice.R_Water, invoice.Water_Read, invoice.R_WaterVal,
                invoice.debts_value, invoice.Water_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // الدين الحالي لكل عداد هو قيمة أحدث فاتورة بالتاريخ، مع كسر التعادل بمعرّف الفاتورة.
        var latestDebtByMeter = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());

        // قيمة الإجمالي تظل مجموع قيم الفواتير المطابقة، والدين لا يدخل في هذا الجمع.
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (!meterNumber.HasValue || invoice.MeterNumber == meterNumber.Value))
            .ToList();

        // نضع دينًا واحدًا لكل عداد على أحدث فاتورة ظاهرة حتى تحسب قوالب المجموعات إجمالي الدين دون تكرار.
        var latestVisibleIdByMeter = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByMeter[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].Equals(invoice.Id)
                    ? latestDebtByMeter[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.MeterNumber)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

    #region بيانات شاشة تقارير فواتير الكهرباء للمقرات المملوكة
    // يجلب الفواتير ويضيف مستفيد أحدث عقد للمبنى، ثم يحدد أحدث دين لكل عداد قبل مرشح التاريخ.
    internal async Task<List<OwnedPowerReportRow>> SearchOwnedPowerInvoicesAsync(PremisesKind kind, T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, long? meterNumber, CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedPowerInvoicesAsync(selected, from, to, meterNumber, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Powers.AsNoTracking()
            .Where(invoice => invoice.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // يطبّق اختيار المبنى عند تفعيله، ويترك جميع مباني الموقع عند عدم اختياره.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && invoice.T_OwnedPremise.Location_ID == selected.Location_ID
                && invoice.T_OwnedPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenBy(invoice => invoice.R_power).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedPowerReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_OwnedPremise.In_Location_ID!.Value,
                invoice.T_OwnedPremise.T_Inventory_Location.In_Location,
                invoice.T_OwnedPremise.T_Inventory_Location.Address,
                invoice.Branch_ID, invoice.R_power, invoice.power_Read, invoice.R_powerVal,
                invoice.debts_value, invoice.Power_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // يحفظ أحدث دين لكل مبنى وعداد، ثم يسمح للتقرير بإظهاره مرة واحدة فقط.
        var latestDebtByMeter = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (!meterNumber.HasValue || invoice.MeterNumber == meterNumber.Value))
            .ToList();

        var latestVisibleIdByMeter = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByMeter[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].Equals(invoice.Id)
                    ? latestDebtByMeter[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.MeterNumber)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

    #region بيانات شاشة تقارير فواتير الهاتف للمباني المملوكة
    // يجلب الفواتير ومستفيد أحدث عقد للمبنى، ويحسب دينًا واحدًا لكل هاتف قبل تصفية التاريخ.
    internal async Task<List<OwnedPhoneReportRow>> SearchOwnedPhoneInvoicesAsync(PremisesKind kind, T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, string? phoneNumber, CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedPhoneInvoicesAsync(selected, from, to, phoneNumber, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Phones.AsNoTracking()
            .Where(invoice => invoice.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // يضيّق التقرير إلى المبنى المختار عند وجوده، ويترك بقية مباني الموقع ضمن النتيجة عند تركه فارغًا.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && invoice.T_OwnedPremise.Location_ID == selected.Location_ID
                && invoice.T_OwnedPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenBy(invoice => invoice.V_Phone).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedPhoneReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_OwnedPremise.In_Location_ID!.Value,
                invoice.T_OwnedPremise.T_Inventory_Location.In_Location,
                invoice.T_OwnedPremise.T_Inventory_Location.Address,
                invoice.Branch_ID, invoice.V_Phone, invoice.benef, invoice.Phone_Value,
                invoice.debts_value, invoice.phone_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // يستخدم أحدث سجل للهاتف نفسه في المبنى لحساب الدين مرة واحدة فقط.
        var latestDebtByPhone = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (phoneNumber is null || string.Equals(invoice.PhoneNumber, phoneNumber, StringComparison.Ordinal)))
            .ToList();

        // يضع قيمة الدين على أحدث فاتورة ظاهرة للهاتف كي لا تتكرر في إجماليات التقارير.
        var latestVisibleIdByPhone = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByPhone[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber }].Equals(invoice.Id)
                    ? latestDebtByPhone[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.PhoneNumber, StringComparer.CurrentCulture)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

    #region بيانات شاشة تقارير عقود التأمين للمباني المملوكة
    // يعيد عقود التأمين ضمن الفرع والموقع الحاليين، مع مرشحات اختيارية للمبنى والتاريخ والشركة والنوع.
    internal async Task<List<OwnedInsuranceReportRow>> SearchOwnedInsuranceContractsAsync(PremisesKind kind,
        T_Inventory_Location? selected, DateOnly? from, DateOnly? to, int? companyId, int? typeId,
        CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedInsuranceContractsAsync(selected, from, to, companyId, typeId, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Insucs.AsNoTracking()
            .Where(contract => contract.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));

        // يطابق المبنى بمفاتيحه المركبة حتى لا تختلط سجلات الفروع أو المواقع ذات الأسماء المتشابهة.
        if (selected is not null)
            query = query.Where(contract => contract.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && contract.T_OwnedPremise.Location_ID == selected.Location_ID
                && contract.T_OwnedPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Date_Input >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Date_Input <= to.Value);
        if (companyId.HasValue) query = query.Where(contract => contract.insu_Compny_ID == companyId.Value);
        if (typeId.HasValue) query = query.Where(contract => contract.INS_TYPE_ID == typeId.Value);

        return await query
            .OrderBy(contract => contract.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenBy(contract => contract.T_insu_Compny.insu_Compny)
            .ThenBy(contract => contract.T_instu_Type.instu_Type)
            .ThenByDescending(contract => contract.Date_Input).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedInsuranceReportRow(contract.ID, contract.RentalPremises_ID,
                contract.T_OwnedPremise.In_Location_ID!.Value,
                contract.T_OwnedPremise.T_Inventory_Location.In_Location,
                contract.T_OwnedPremise.T_Inventory_Location.Address,
                contract.Branch_ID, contract.insu_Compny_ID, contract.T_insu_Compny.insu_Compny,
                contract.INS_TYPE_ID, contract.T_instu_Type.instu_Type, contract.INS_Value,
                contract.Date_Input, contract.From_Date, contract.To_Date,
                contract.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion

    #region بيانات شاشة تقارير عقود شركات الخدمات للمباني المملوكة
    // يجلب عقود الخدمات للمباني المملوكة مع تصفية اختيارية بالشركة والنوع والتاريخ.
    internal async Task<List<OwnedServiceReportRow>> SearchOwnedServiceContractsAsync(PremisesKind kind,
        T_Inventory_Location? selected, DateOnly? from, DateOnly? to, int? companyId, int? typeId,
        CancellationToken token)
    {
        // يستخدم التقرير نفسه جدول المقرات المؤجرة عند فتحه من قسم المؤجرة.
        if (kind == PremisesKind.Rented) return await SearchRentedServiceContractsAsync(selected, from, to, companyId, typeId, token);
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_OwnedPremises_Serivecs.AsNoTracking()
            .Where(contract => contract.T_OwnedPremise.In_Location_ID.HasValue);
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));

        // يقيد المبنى بمفتاحه المركب حتى لا تختلط المواقع أو الفروع المتشابهة.
        if (selected is not null)
            query = query.Where(contract => contract.T_OwnedPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_OwnedPremise.Branch_ID == selected.Branch_ID
                && contract.T_OwnedPremise.Location_ID == selected.Location_ID
                && contract.T_OwnedPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Date_Input >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Date_Input <= to.Value);
        if (companyId.HasValue) query = query.Where(contract => contract.Service_Compny_ID == companyId.Value);
        if (typeId.HasValue) query = query.Where(contract => contract.Sevice_Compny_Type_ID == typeId.Value);

        return await query
            .OrderBy(contract => contract.T_OwnedPremise.T_Inventory_Location.In_Location)
            .ThenBy(contract => contract.T_Service_Compny.Service_Compny)
            .ThenBy(contract => contract.T_Sevice_Compny_Type.Sevice_Compny_Type)
            .ThenByDescending(contract => contract.Date_Input).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedServiceReportRow(contract.ID, contract.RentalPremises_ID,
                contract.T_OwnedPremise.In_Location_ID!.Value,
                contract.T_OwnedPremise.T_Inventory_Location.In_Location,
                contract.T_OwnedPremise.T_Inventory_Location.Address,
                contract.Branch_ID, contract.Service_Compny_ID, contract.T_Service_Compny.Service_Compny,
                contract.Sevice_Compny_Type_ID, contract.T_Sevice_Compny_Type.Sevice_Compny_Type,
                contract.Contrect_ID ?? string.Empty, contract.INS_Value, contract.Date_Input,
                contract.From_Date, contract.To_Date,
                contract.T_OwnedPremise.T_OwnedPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion


    #region تقارير المباني المؤجرة بنفس قوالب المملوكة
#region بيانات شاشة تقرير عقود المقرات المؤجرة
    // يبحث في عقود المقر المختار ويطبق فقط مرشحات التاريخ والمستفيد المفعلة في الشاشة.
    internal async Task<List<OwnedContractReportRow>> SearchRentedContractsAsync(T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, T_Benef? selectedBeneficiary, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Contrects.AsNoTracking();
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));
        // اختيار مبنى يضيّق النتائج، وتركه فارغًا يعرض عقود جميع المباني ضمن مجموعات مستقلة.
        if (selected is not null)
            query = query.Where(contract => contract.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_RentalPremise.Branch_ID == selected.Branch_ID
                && contract.T_RentalPremise.Location_ID == selected.Location_ID
                && contract.T_RentalPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Cont_date >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Cont_date <= to.Value);
        if (selectedBeneficiary is not null) query = query.Where(contract => contract.Benef_ID == selectedBeneficiary.Benef_ID
            && contract.Branch_ID == selectedBeneficiary.Branch_ID && contract.Location_ID == selectedBeneficiary.Location_ID
            && contract.Location == selectedBeneficiary.Location);

        return await query.OrderBy(contract => contract.T_RentalPremise.build_name)
            .ThenByDescending(contract => contract.Cont_date).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedContractReportRow(contract.ID,
                contract.T_RentalPremise.In_Location_ID,
                contract.T_RentalPremise.build_name,
                contract.Cont_date, contract.T_Benef.Benef, contract.Cont_data,
                contract.T_RentalPremise.Address, contract.T_RentalPremise.Branch_ID,
                contract.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion

#region بيانات شاشة تقارير فواتير المياه للمقرات المملوكة
    // يجلب فواتير نطاق المستخدم ويضيف مستفيد أحدث عقد للمبنى، ثم يحدد أحدث دين لكل عداد قبل مرشح التاريخ.
    internal async Task<List<OwnedWaterReportRow>> SearchRentedWaterInvoicesAsync(T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, long? meterNumber, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Waters.AsNoTracking();
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // خيار المبنى يضيّق التقرير عند تفعيله، بينما الفراغ يجلب كل المباني المؤجرة في موقع المستخدم.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_RentalPremise.Branch_ID == selected.Branch_ID
                && invoice.T_RentalPremise.Location_ID == selected.Location_ID
                && invoice.T_RentalPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_RentalPremise.build_name)
            .ThenBy(invoice => invoice.R_Water).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedWaterReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_RentalPremise.In_Location_ID,
                invoice.T_RentalPremise.build_name,
                invoice.T_RentalPremise.Address,
                invoice.Branch_ID, invoice.R_Water, invoice.Water_Read, invoice.R_WaterVal,
                invoice.debts_value, invoice.Water_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // الدين الحالي لكل عداد هو قيمة أحدث فاتورة بالتاريخ، مع كسر التعادل بمعرّف الفاتورة.
        var latestDebtByMeter = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());

        // قيمة الإجمالي تظل مجموع قيم الفواتير المطابقة، والدين لا يدخل في هذا الجمع.
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (!meterNumber.HasValue || invoice.MeterNumber == meterNumber.Value))
            .ToList();

        // نضع دينًا واحدًا لكل عداد على أحدث فاتورة ظاهرة حتى تحسب قوالب المجموعات إجمالي الدين دون تكرار.
        var latestVisibleIdByMeter = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByMeter[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].Equals(invoice.Id)
                    ? latestDebtByMeter[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.MeterNumber)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

#region بيانات شاشة تقارير فواتير الكهرباء للمقرات المملوكة
    // يجلب الفواتير ويضيف مستفيد أحدث عقد للمبنى، ثم يحدد أحدث دين لكل عداد قبل مرشح التاريخ.
    internal async Task<List<OwnedPowerReportRow>> SearchRentedPowerInvoicesAsync(T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, long? meterNumber, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Powers.AsNoTracking();
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // يطبّق اختيار المبنى عند تفعيله، ويترك جميع مباني الموقع عند عدم اختياره.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_RentalPremise.Branch_ID == selected.Branch_ID
                && invoice.T_RentalPremise.Location_ID == selected.Location_ID
                && invoice.T_RentalPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_RentalPremise.build_name)
            .ThenBy(invoice => invoice.R_power).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedPowerReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_RentalPremise.In_Location_ID,
                invoice.T_RentalPremise.build_name,
                invoice.T_RentalPremise.Address,
                invoice.Branch_ID, invoice.R_power, invoice.power_Read, invoice.R_powerVal,
                invoice.debts_value, invoice.Power_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // يحفظ أحدث دين لكل مبنى وعداد، ثم يسمح للتقرير بإظهاره مرة واحدة فقط.
        var latestDebtByMeter = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (!meterNumber.HasValue || invoice.MeterNumber == meterNumber.Value))
            .ToList();

        var latestVisibleIdByMeter = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByMeter[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].Equals(invoice.Id)
                    ? latestDebtByMeter[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.MeterNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.MeterNumber)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

#region بيانات شاشة تقارير فواتير الهاتف للمباني المملوكة
    // يجلب الفواتير ومستفيد أحدث عقد للمبنى، ويحسب دينًا واحدًا لكل هاتف قبل تصفية التاريخ.
    internal async Task<List<OwnedPhoneReportRow>> SearchRentedPhoneInvoicesAsync(T_Inventory_Location? selected,
        DateOnly? from, DateOnly? to, string? phoneNumber, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Phones.AsNoTracking();
        if (!allBranchScope) query = query.Where(invoice => invoice.Branch_ID == scope.Branch_ID
            && (branchScope || (invoice.Location_ID == scope.Location_ID && invoice.Location == scope.Location)));

        // يضيّق التقرير إلى المبنى المختار عند وجوده، ويترك بقية مباني الموقع ضمن النتيجة عند تركه فارغًا.
        if (selected is not null)
            query = query.Where(invoice => invoice.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && invoice.T_RentalPremise.Branch_ID == selected.Branch_ID
                && invoice.T_RentalPremise.Location_ID == selected.Location_ID
                && invoice.T_RentalPremise.Location == selected.Location);

        var allInvoices = await query
            .OrderBy(invoice => invoice.T_RentalPremise.build_name)
            .ThenBy(invoice => invoice.V_Phone).ThenByDescending(invoice => invoice.Date_Input)
            .ThenByDescending(invoice => invoice.ID)
            .Select(invoice => new OwnedPhoneReportRow(invoice.ID, invoice.RentalPremises_ID,
                invoice.T_RentalPremise.In_Location_ID,
                invoice.T_RentalPremise.build_name,
                invoice.T_RentalPremise.Address,
                invoice.Branch_ID, invoice.V_Phone, invoice.benef, invoice.Phone_Value,
                invoice.debts_value, invoice.phone_inv, invoice.Date_Input, invoice.From_Date, invoice.To_Date,
                invoice.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);

        // يستخدم أحدث سجل للهاتف نفسه في المبنى لحساب الدين مرة واحدة فقط.
        var latestDebtByPhone = allInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First());
        var visibleInvoices = allInvoices.Where(invoice => (!from.HasValue || invoice.InvoiceDate >= from.Value)
                && (!to.HasValue || invoice.InvoiceDate <= to.Value)
                && (phoneNumber is null || string.Equals(invoice.PhoneNumber, phoneNumber, StringComparison.Ordinal)))
            .ToList();

        // يضع قيمة الدين على أحدث فاتورة ظاهرة للهاتف كي لا تتكرر في إجماليات التقارير.
        var latestVisibleIdByPhone = visibleInvoices.GroupBy(invoice => new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber })
            .ToDictionary(group => group.Key, group => group.OrderByDescending(invoice => invoice.InvoiceDate)
                .ThenByDescending(invoice => invoice.Id).First().Id);
        return visibleInvoices.Select(invoice => invoice with
            {
                LatestDebtContribution = latestVisibleIdByPhone[
                    new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber }].Equals(invoice.Id)
                    ? latestDebtByPhone[new { invoice.BranchId, invoice.BuildingId, invoice.PremiseId, invoice.PhoneNumber }].DebtValue
                    : 0
            })
            .OrderBy(invoice => invoice.Premise, StringComparer.CurrentCulture)
            .ThenBy(invoice => invoice.PhoneNumber, StringComparer.CurrentCulture)
            .ThenByDescending(invoice => invoice.InvoiceDate).ThenByDescending(invoice => invoice.Id)
            .ToList();
    }
    #endregion

#region بيانات شاشة تقارير عقود التأمين للمباني المملوكة
    // يعيد عقود التأمين ضمن الفرع والموقع الحاليين، مع مرشحات اختيارية للمبنى والتاريخ والشركة والنوع.
    internal async Task<List<OwnedInsuranceReportRow>> SearchRentedInsuranceContractsAsync(
        T_Inventory_Location? selected, DateOnly? from, DateOnly? to, int? companyId, int? typeId,
        CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Insucs.AsNoTracking();
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));

        // يطابق المبنى بمفاتيحه المركبة حتى لا تختلط سجلات الفروع أو المواقع ذات الأسماء المتشابهة.
        if (selected is not null)
            query = query.Where(contract => contract.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_RentalPremise.Branch_ID == selected.Branch_ID
                && contract.T_RentalPremise.Location_ID == selected.Location_ID
                && contract.T_RentalPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Date_Input >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Date_Input <= to.Value);
        if (companyId.HasValue) query = query.Where(contract => contract.insu_Compny_ID == companyId.Value);
        if (typeId.HasValue) query = query.Where(contract => contract.INS_TYPE_ID == typeId.Value);

        return await query
            .OrderBy(contract => contract.T_RentalPremise.build_name)
            .ThenBy(contract => contract.T_insu_Compny.insu_Compny)
            .ThenBy(contract => contract.T_instu_Type.instu_Type)
            .ThenByDescending(contract => contract.Date_Input).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedInsuranceReportRow(contract.ID, contract.RentalPremises_ID,
                contract.T_RentalPremise.In_Location_ID,
                contract.T_RentalPremise.build_name,
                contract.T_RentalPremise.Address,
                contract.Branch_ID, contract.insu_Compny_ID, contract.T_insu_Compny.insu_Compny,
                contract.INS_TYPE_ID, contract.T_instu_Type.instu_Type, contract.INS_Value,
                contract.Date_Input, contract.From_Date, contract.To_Date,
                contract.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion

#region بيانات شاشة تقارير عقود شركات الخدمات للمباني المملوكة
    // يجلب عقود الخدمات للمباني المملوكة مع تصفية اختيارية بالشركة والنوع والتاريخ.
    internal async Task<List<OwnedServiceReportRow>> SearchRentedServiceContractsAsync(
        T_Inventory_Location? selected, DateOnly? from, DateOnly? to, int? companyId, int? typeId,
        CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var query = db.T_RentalPremises_Serivecs.AsNoTracking();
        if (!allBranchScope) query = query.Where(contract => contract.Branch_ID == scope.Branch_ID
            && (branchScope || (contract.Location_ID == scope.Location_ID && contract.Location == scope.Location)));

        // يقيد المبنى بمفتاحه المركب حتى لا تختلط المواقع أو الفروع المتشابهة.
        if (selected is not null)
            query = query.Where(contract => contract.T_RentalPremise.In_Location_ID == selected.In_Location_ID
                && contract.T_RentalPremise.Branch_ID == selected.Branch_ID
                && contract.T_RentalPremise.Location_ID == selected.Location_ID
                && contract.T_RentalPremise.Location == selected.Location);
        if (from.HasValue) query = query.Where(contract => contract.Date_Input >= from.Value);
        if (to.HasValue) query = query.Where(contract => contract.Date_Input <= to.Value);
        if (companyId.HasValue) query = query.Where(contract => contract.Service_Compny_ID == companyId.Value);
        if (typeId.HasValue) query = query.Where(contract => contract.Sevice_Compny_Type_ID == typeId.Value);

        return await query
            .OrderBy(contract => contract.T_RentalPremise.build_name)
            .ThenBy(contract => contract.T_Service_Compny.Service_Compny)
            .ThenBy(contract => contract.T_Sevice_Compny_Type.Sevice_Compny_Type)
            .ThenByDescending(contract => contract.Date_Input).ThenByDescending(contract => contract.ID)
            .Select(contract => new OwnedServiceReportRow(contract.ID, contract.RentalPremises_ID,
                contract.T_RentalPremise.In_Location_ID,
                contract.T_RentalPremise.build_name,
                contract.T_RentalPremise.Address,
                contract.Branch_ID, contract.Service_Compny_ID, contract.T_Service_Compny.Service_Compny,
                contract.Sevice_Compny_Type_ID, contract.T_Sevice_Compny_Type.Sevice_Compny_Type,
                contract.Contrect_ID ?? string.Empty, contract.INS_Value, contract.Date_Input,
                contract.From_Date, contract.To_Date,
                contract.T_RentalPremise.T_RentalPremises_Contrects
                    .OrderByDescending(item => item.Cont_date).ThenByDescending(item => item.ID)
                    .Select(item => item.T_Benef.Benef).FirstOrDefault() ?? string.Empty))
            .ToListAsync(token);
    }
    #endregion
    #endregion

    #region إحصاءات المقرات السنوية
    internal async Task<(int? Owned, int? Rented)> CountAsync(int year, bool owned, bool rented, CancellationToken token)
    {
        await using var db = createContext();
        var site = await GetScopeAsync(db, token);
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        int? ownedCount = owned ? await db.T_OwnedPremises.CountAsync(p => p.Branch_ID == site.Branch_ID
            && p.Location_ID == site.Location_ID && p.Location == site.Location && p.In_Location_ID != null
            && p.Date_Modify >= from && p.Date_Modify <= to, token) : null;
        int? rentedCount = rented ? await db.T_RentalPremises.CountAsync(p => p.Branch_ID == site.Branch_ID
            && p.Location_ID == site.Location_ID && p.Location == site.Location
            && p.Date_Modify >= from && p.Date_Modify <= to, token) : null;
        return (ownedCount, rentedCount);
    }

    // يمثّل اختيار مقر واحد مع نوعه لأن أرقام المقرات المملوكة والمؤجرة قد تتكرر.
    internal sealed record PremisesStatisticsChoice(int BuildingId, PremisesKind Kind, string Name)
    {
        public string Caption => $"{Name} — {(Kind == PremisesKind.Owned ? "مملوك" : "مؤجر")}";
    }

    // يحمل القيم المالية لكل نوع حصر، مع إبقاء صف الإجمالي العام مشتقًا من الأرقام نفسها.
    internal sealed record PremisesStatisticsValues(decimal Water, decimal Power, decimal Phone,
        decimal Insurance, decimal Services, decimal WaterDebt, decimal PowerDebt, decimal PhoneDebt)
    {
        public decimal Expenses => Water + Power + Phone + Insurance + Services;
        public decimal Debts => WaterDebt + PowerDebt + PhoneDebt;
        public static PremisesStatisticsValues operator +(PremisesStatisticsValues left, PremisesStatisticsValues right) =>
            new(left.Water + right.Water, left.Power + right.Power, left.Phone + right.Phone,
                left.Insurance + right.Insurance, left.Services + right.Services,
                left.WaterDebt + right.WaterDebt, left.PowerDebt + right.PowerDebt, left.PhoneDebt + right.PhoneDebt);
    }

    internal sealed record PremisesStatisticsReport(DateOnly From, DateOnly To, string BuildingCaption,
        string BranchName, string DepartmentName, string UnitName, string DepartmentHead, string UnitHead,
        PremisesStatisticsValues Owned, PremisesStatisticsValues Rented)
    {
        public PremisesStatisticsValues Total => Owned + Rented;
    }

    // يجمع مصروفات المقرات ضمن الموقع الحالي، ويحتسب آخر رصيد دين لكل عداد ظهر في الفترة.
    internal async Task<PremisesStatisticsReport> LoadPremisesStatisticsAsync(DateOnly from, DateOnly to,
        PremisesStatisticsChoice? selected, bool includeOwned, bool includeRented, CancellationToken token)
    {
        await using var db = createContext();
        var scope = await GetScopeAsync(db, token);
        var owned = db.T_OwnedPremises.Where(p => p.Branch_ID == scope.Branch_ID
            && (branchScope || (p.Location_ID == scope.Location_ID && p.Location == scope.Location)));
        var rented = db.T_RentalPremises.Where(p => p.Branch_ID == scope.Branch_ID
            && (branchScope || (p.Location_ID == scope.Location_ID && p.Location == scope.Location)));

        if (selected?.Kind == PremisesKind.Owned)
            owned = owned.Where(p => p.In_Location_ID == selected.BuildingId);
        if (selected?.Kind == PremisesKind.Rented)
            rented = rented.Where(p => p.In_Location_ID == selected.BuildingId);
        if (!includeOwned) owned = owned.Where(_ => false);
        if (!includeRented) rented = rented.Where(_ => false);

        // يقيّد كل جدول بعلاقات المقرات الأربعة لضمان عدم جمع بيانات فرع أو موقع آخر.
        var owWaterAll = db.T_OwnedPremises_Waters.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var reWaterAll = db.T_RentalPremises_Waters.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var owPowerAll = db.T_OwnedPremises_Powers.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var rePowerAll = db.T_RentalPremises_Powers.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var owPhoneAll = db.T_OwnedPremises_Phones.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var rePhoneAll = db.T_RentalPremises_Phones.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)));
        var owWater = owWaterAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var reWater = reWaterAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var owPower = owPowerAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var rePower = rePowerAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var owPhone = owPhoneAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var rePhone = rePhoneAll.Where(x => x.Date_Input >= from && x.Date_Input <= to);
        var owInsurance = db.T_OwnedPremises_Insucs.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)) && x.Date_Input >= from && x.Date_Input <= to);
        var reInsurance = db.T_RentalPremises_Insucs.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)) && x.Date_Input >= from && x.Date_Input <= to);
        var owServices = db.T_OwnedPremises_Serivecs.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)) && x.Date_Input >= from && x.Date_Input <= to);
        var reServices = db.T_RentalPremises_Serivecs.Where(x => x.Branch_ID == scope.Branch_ID
            && (branchScope || (x.Location_ID == scope.Location_ID && x.Location == scope.Location)) && x.Date_Input >= from && x.Date_Input <= to);

        if (selected?.Kind == PremisesKind.Owned)
        {
            owWater = owWater.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owPower = owPower.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owPhone = owPhone.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owWaterAll = owWaterAll.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owPowerAll = owPowerAll.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owPhoneAll = owPhoneAll.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owInsurance = owInsurance.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            owServices = owServices.Where(x => x.T_OwnedPremise.In_Location_ID == selected.BuildingId);
            reWater = reWater.Where(_ => false); rePower = rePower.Where(_ => false); rePhone = rePhone.Where(_ => false);
            reInsurance = reInsurance.Where(_ => false); reServices = reServices.Where(_ => false);
            reWaterAll = reWaterAll.Where(_ => false); rePowerAll = rePowerAll.Where(_ => false); rePhoneAll = rePhoneAll.Where(_ => false);
        }
        else if (selected?.Kind == PremisesKind.Rented)
        {
            reWater = reWater.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            rePower = rePower.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            rePhone = rePhone.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            reWaterAll = reWaterAll.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            rePowerAll = rePowerAll.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            rePhoneAll = rePhoneAll.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            reInsurance = reInsurance.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            reServices = reServices.Where(x => x.T_RentalPremise.In_Location_ID == selected.BuildingId);
            owWater = owWater.Where(_ => false); owPower = owPower.Where(_ => false); owPhone = owPhone.Where(_ => false);
            owWaterAll = owWaterAll.Where(_ => false); owPowerAll = owPowerAll.Where(_ => false); owPhoneAll = owPhoneAll.Where(_ => false);
            owInsurance = owInsurance.Where(_ => false); owServices = owServices.Where(_ => false);
        }
        if (!includeOwned)
        {
            owWater = owWater.Where(_ => false); owPower = owPower.Where(_ => false); owPhone = owPhone.Where(_ => false);
            owInsurance = owInsurance.Where(_ => false); owServices = owServices.Where(_ => false);
            owWaterAll = owWaterAll.Where(_ => false); owPowerAll = owPowerAll.Where(_ => false); owPhoneAll = owPhoneAll.Where(_ => false);
        }
        if (!includeRented)
        {
            reWater = reWater.Where(_ => false); rePower = rePower.Where(_ => false); rePhone = rePhone.Where(_ => false);
            reWaterAll = reWaterAll.Where(_ => false); rePowerAll = rePowerAll.Where(_ => false); rePhoneAll = rePhoneAll.Where(_ => false);
            reInsurance = reInsurance.Where(_ => false); reServices = reServices.Where(_ => false);
        }

        var ownedValues = new PremisesStatisticsValues(
            await owWater.SumAsync(x => (decimal?)x.R_WaterVal, token) ?? 0m,
            await owPower.SumAsync(x => (decimal?)x.R_powerVal, token) ?? 0m,
            await owPhone.SumAsync(x => (decimal?)x.Phone_Value, token) ?? 0m,
            await owInsurance.SumAsync(x => (decimal?)x.INS_Value, token) ?? 0m,
            await owServices.SumAsync(x => (decimal?)x.INS_Value, token) ?? 0m,
            await LatestMeterDebtAsync(owWater, owWaterAll, x => x.R_Water, x => x.ID, x => x.debts_value, token),
            await LatestMeterDebtAsync(owPower, owPowerAll, x => x.R_power, x => x.ID, x => x.debts_value, token),
            await LatestMeterDebtAsync(owPhone, owPhoneAll, x => x.V_Phone, x => x.ID, x => x.debts_value, token));
        var rentedValues = new PremisesStatisticsValues(
            await reWater.SumAsync(x => (decimal?)x.R_WaterVal, token) ?? 0m,
            await rePower.SumAsync(x => (decimal?)x.R_powerVal, token) ?? 0m,
            await rePhone.SumAsync(x => (decimal?)x.Phone_Value, token) ?? 0m,
            await reInsurance.SumAsync(x => (decimal?)x.INS_Value, token) ?? 0m,
            await reServices.SumAsync(x => (decimal?)x.INS_Value, token) ?? 0m,
            await LatestMeterDebtAsync(reWater, reWaterAll, x => x.R_Water, x => x.ID, x => x.debts_value, token),
            await LatestMeterDebtAsync(rePower, rePowerAll, x => x.R_power, x => x.ID, x => x.debts_value, token),
            await LatestMeterDebtAsync(rePhone, rePhoneAll, x => x.V_Phone, x => x.ID, x => x.debts_value, token));

        string buildingCaption = selected?.Caption ?? "جميع المقرات";
        var (departmentName, unitName) = T_OwnedPremise.GetOrganizationNames(scope.Branch_ID);
        var (departmentHead, unitHead) = T_OwnedPremise.GetOrganizationNamesuser(scope.Branch_ID);
        return new PremisesStatisticsReport(from, to, buildingCaption, App.Branch_Name ?? string.Empty,
            departmentName, unitName, departmentHead, unitHead, ownedValues, rentedValues);
    }

    // يحسب الدين الحالي لعداد ظهر له سجل في الفترة، موافقًا لمنطق الإحصائية القديمة.
    private static async Task<decimal> LatestMeterDebtAsync<TEntity, TMeter>(IQueryable<TEntity> periodQuery,
        IQueryable<TEntity> historyQuery, System.Linq.Expressions.Expression<Func<TEntity, TMeter>> meterSelector,
        System.Linq.Expressions.Expression<Func<TEntity, long>> idSelector,
        System.Linq.Expressions.Expression<Func<TEntity, decimal>> debtSelector, CancellationToken token)
        where TEntity : class
    {
        // لا نحسب دين عداد لم يظهر في فترة التقرير، ثم نطلب آخر أرصدته التاريخية في نطاق المقر المحدد.
        var meter = meterSelector.Compile();
        var id = idSelector.Compile();
        var debt = debtSelector.Compile();
        // يربط سجل الفترة بسجله التاريخي بالمقر ورقم العداد معًا؛ فرقم العداد قد يتكرر بمقر آخر.
        var historyParameter = System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "history");
        var periodParameter = System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "period");
        var propertyMethod = typeof(EF).GetMethod(nameof(EF.Property))!;
        var historyPremise = System.Linq.Expressions.Expression.Call(propertyMethod.MakeGenericMethod(typeof(long)),
            historyParameter, System.Linq.Expressions.Expression.Constant("RentalPremises_ID"));
        var periodPremise = System.Linq.Expressions.Expression.Call(propertyMethod.MakeGenericMethod(typeof(long)),
            periodParameter, System.Linq.Expressions.Expression.Constant("RentalPremises_ID"));
        var historyMeter = new ReplaceParameterVisitor(meterSelector.Parameters[0], historyParameter).Visit(meterSelector.Body)!;
        var periodMeter = new ReplaceParameterVisitor(meterSelector.Parameters[0], periodParameter).Visit(meterSelector.Body)!;
        var samePremiseAndMeter = System.Linq.Expressions.Expression.AndAlso(
            System.Linq.Expressions.Expression.Equal(periodPremise, historyPremise),
            System.Linq.Expressions.Expression.Equal(periodMeter, historyMeter));
        var periodMatch = System.Linq.Expressions.Expression.Lambda<Func<TEntity, bool>>(samePremiseAndMeter, periodParameter);
        var hasPeriodRecord = System.Linq.Expressions.Expression.Call(typeof(Queryable), nameof(Queryable.Any),
            [typeof(TEntity)], periodQuery.Expression, System.Linq.Expressions.Expression.Quote(periodMatch));
        var historyFilter = System.Linq.Expressions.Expression.Lambda<Func<TEntity, bool>>(hasPeriodRecord, historyParameter);
        var records = await historyQuery.Where(historyFilter)
            .Select(entity => new { Entity = entity, Date = EF.Property<DateOnly>(entity, "Date_Input"),
                PremiseId = EF.Property<long>(entity, "RentalPremises_ID") })
            .ToListAsync(token);
        return records.GroupBy(item => new { item.PremiseId, Meter = meter(item.Entity) })
            .Select(group => group.OrderByDescending(item => item.Date).ThenByDescending(item => id(item.Entity)).First())
            .Sum(item => debt(item.Entity));
    }

    // يستبدل معامل محدد داخل تعبير اختيار العداد لتجهيز شرط SQL لنفس الرقم.
    private sealed class ReplaceParameterVisitor(System.Linq.Expressions.ParameterExpression from,
        System.Linq.Expressions.ParameterExpression to) : System.Linq.Expressions.ExpressionVisitor
    {
        protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
    #endregion
}
