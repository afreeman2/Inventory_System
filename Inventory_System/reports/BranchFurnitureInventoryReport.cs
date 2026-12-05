using DevExpress.XtraReports.UI;
using Inventory_System.Furniture;
using Inventory_System.Models;

namespace Inventory_System.reports;

// يجهز تفاصيل الفروع لقالب الأثاث المعتمد دون إعادة بناء عناصر التصميم.
internal static class BranchFurnitureInventoryReport
{
    #region ربط صفوف تقارير الفروع بالقالب الأصلي
    // يحول رؤوس الكشوف وتفاصيلها إلى صفوف القالب ويحافظ على مفاتيح الفرع والمقر والحصر.
    public static XtraReport Create(IReadOnlyList<BranchFurnitureReportRow> rows)
    {
        var reportRows = rows.SelectMany(record => record.Details.Select(detail =>
        {
            var organization = T_Inventory_Location.GetOrganizationNames(record.BranchId);
            var heads = T_Inventory_Location.GetOrganizationNamesuser(record.BranchId);
            return new FurnitureReportRow(record.RecordId, record.DateText, record.Building, record.Description,
                detail.Management, detail.Section, detail.Type, detail.Count, detail.Notes)
            {
                BuildingId = record.BuildingId,
                BranchId = record.BranchId,
                BranchName = record.BranchName,
                DepartmentName = organization.Department,
                UnitName = organization.Unit,
                DepartmentHead = heads.depuser,
                UnitHead = heads.Unituser
            };
        })).ToList();

        var report = FurnitureInventoryReport.Create("branch_Furniture_ge.repx", reportRows);
        report.DisplayName = "تقارير حصر الأثاث للفروع";
        return report;
    }
    #endregion
}
