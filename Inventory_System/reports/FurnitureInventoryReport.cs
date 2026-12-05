using DevExpress.XtraReports.UI;
using Inventory_System.Furniture;
using Inventory_System.Models;
using System.IO;

namespace Inventory_System.reports;

// يحمّل قوالب الأثاث الأصلية ويربطها بصفوف التقارير دون تغيير تصميمها.
internal static class FurnitureInventoryReport
{
    #region تحميل قوالب الأثاث وربط بياناتها
    private static readonly IReadOnlyDictionary<string, string> Expressions = new Dictionary<string, string>
    {
        ["[T_Furniture_Lists].[notes]"] = "[Notes]",
        ["[T_Furniture_Lists].[T_Section].[Secti]"] = "[Section]",
        ["[T_Furniture_Lists].[T_Manage].[Manag]"] = "[Management]",
        ["[T_Furniture_Lists].[CountNo]"] = "[Count]",
        ["[T_Furniture_Lists].[T_Furniture_Type].[Furniture_Type]"] = "[Type]",
        ["[T_Inventory_Location].[deporunit]"] = "[UnitName]",
        ["[T_Inventory_Location].[mangordep]"] = "[DepartmentName]",
        ["[T_Inventory_Location].[T_Location].[Branch].[Branch]"] = "[BranchName]",
        ["[T_Inventory_Location].[Unituserdrop]"] = "[UnitHead]",
        ["[T_Inventory_Location].[depuserdrop]"] = "[DepartmentHead]",
        ["[T_Inventory_Location].[In_Location]"] = "[Building]",
        ["[DataDesc]"] = "[Description]",
        ["[doc_date]"] = "[DateText]",
        ["[Furniture_ID]"] = "[RecordId]"
    };

    // يحمّل اسم القالب من مجلد Reports الأصلي بجوار التطبيق ويحوّل مفاتيح مجموعاته فقط.
    public static XtraReport Create(string templateName, IReadOnlyList<FurnitureReportRow> rows,
        bool groupBySection = false)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Reports", templateName);
        var groupFields = new Dictionary<string, string>
        {
            ["Furniture_ID"] = "RecordId",
            ["Build_ID"] = "BuildingId",
            ["doc_date"] = "DateText",
            ["T_Furniture_Lists.Furniture_Type_ID"] = "TypeId",
            ["T_Furniture_Lists.Manag_ID"] = groupBySection ? "SectionId" : "ManagementId",
            ["RentalPremises_ID"] = "BuildingId",
            ["Branch_ID"] = "BranchId"
        };

        var report = OwnedContractsReport.LoadTemplate(path, rows, Expressions, groupFields);
        report.DisplayName = Path.GetFileNameWithoutExtension(templateName);
        if (groupBySection) RenameSectionGroup(report);
        return report;
    }

    // يغيّر عنوان مجموعة القالب وفق اختيار القسم، مع إبقاء الخلايا والألوان والمواضع كما صممها المستخدم.
    private static void RenameSectionGroup(XtraReport report)
    {
        foreach (GroupHeaderBand band in report.Bands.OfType<GroupHeaderBand>())
            foreach (XRLabel label in FindLabels(band))
            {
                // يبدل حقل عنوان المجموعة فقط؛ تبقى أعمدة الإدارة في التفاصيل مرتبطة باسم الإدارة.
                foreach (ExpressionBinding binding in label.ExpressionBindings)
                    if (binding.Expression == "[Management]") binding.Expression = "[Section]";
                if (label.Text.Contains("الإدارة", StringComparison.Ordinal))
                    label.Text = label.Text.Replace("الإدارة", "القسم", StringComparison.Ordinal);
            }
    }

    // يعثر على عناوين XRLabel حتى عند وضعها داخل جداول أو حاويات القالب.
    private static IEnumerable<XRLabel> FindLabels(XRControl control)
    {
        if (control is XRLabel label) yield return label;
        foreach (XRControl child in control.Controls)
            foreach (XRLabel nested in FindLabels(child)) yield return nested;
    }
    #endregion
}
