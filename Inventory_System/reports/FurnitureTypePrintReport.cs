using System.Data;
using System.IO;
using System.Xml;
using DevExpress.XtraReports.UI;
using Inventory_System.Furniture;

namespace Inventory_System.reports;

// يجهز قائمة أنواع الأثاث من القالب الأصلي، ويجهز باركود الأنواع للطباعة عبر DevExpress.
internal static class FurnitureTypePrintReport
{
    #region مسار قالب باركود الأثاث
    // يعتمد طبع ملصقات أنواع الأثاث على القالب الأصلي الذي حدده المستخدم في Maintenance_app.
    private const string BarcodeTemplatePath = @"D:\0العمل الجديد\Maintenance_app\Maintenance_app\bin\x64\Release\net10.0-windows\Reports\barcode.repx";
    #endregion

    #region طباعة قائمة أنواع الأثاث بالقالب المعتمد
    // يربط حقول النوع والباركود والفئة بمسميات القالب دون تغيير ملف التصميم.
    public static XtraReport CreateList(IReadOnlyList<FurnitureCatalogRow> rows)
    {
        string templatePath = Path.Combine(AppContext.BaseDirectory, "Reports", "Furniture_list.repx");
        var expressions = new Dictionary<string, string>
        {
            ["[barcode]"] = "[Barcode]",
            ["[fut_char]"] = "[TypeCode]",
            ["[Furniture_Type]"] = "[Name]",
            ["[T_Furniture_Lists].[T_Furniture].[T_Inventory_Location].[deporunit]"] = "[UnitName]",
            ["[T_Furniture_Lists].[T_Furniture].[T_Inventory_Location].[mangordep]"] = "[DepartmentName]",
            ["[T_Furniture_Lists].[T_Furniture].[T_Inventory_Location].[T_Location].[Branch].[Branch]"] = "[BranchName]",
            ["[T_Furniture_Lists].[T_Furniture].[T_Inventory_Location].[Unituserdrop]"] = "[UnitHead]"
        };
        XtraReport report = OwnedContractsReport.LoadTemplate(templatePath, rows, expressions);
        report.DisplayName = "قائمة أنواع الأثاث";
        return report;
    }
    #endregion

    #region طباعة باركود نوع واحد أو مجموعة أنواع
    // يحمّل قالب barcode.repx ويمرر ترميز الصنف ورقم الباركود إلى أداتي النص والباركود.
    public static XtraReport CreateBarcodes(IEnumerable<FurnitureBarcodeLabelRow> rows)
    {
        if (!File.Exists(BarcodeTemplatePath))
            throw new FileNotFoundException("لم يُعثر على قالب طباعة باركود الأثاث في المسار المحدد.", BarcodeTemplatePath);

        // يطابق اسما العمودين التعبيرين الموجودين في أداة Label والباركود داخل القالب.
        var barcodeData = new DataTable();
        barcodeData.Columns.Add("fut_char", typeof(string));
        barcodeData.Columns.Add("barcode", typeof(string));
        foreach (FurnitureBarcodeLabelRow row in rows)
            barcodeData.Rows.Add(row.TypeCode, row.Barcode);

        // يزيل مصدر EF القديم المضمّن قبل فك القالب كي لا يحاول DevExpress إنشاء DbContext غير موثوق.
        var layout = new XmlDocument { XmlResolver = null };
        layout.Load(BarcodeTemplatePath);
        XmlElement reportLayout = layout.DocumentElement
            ?? throw new InvalidDataException("ملف قالب باركود الأثاث فارغ أو غير صالح.");
        reportLayout.RemoveAttribute("DataSource");
        reportLayout.RemoveAttribute("DataMember");
        XmlNode? embeddedDataSources = reportLayout.SelectSingleNode("ComponentStorage");
        embeddedDataSources?.ParentNode?.RemoveChild(embeddedDataSources);

        using var layoutStream = new MemoryStream();
        layout.Save(layoutStream);
        layoutStream.Position = 0;
        var report = new XtraReport();
        report.LoadLayoutFromXml(layoutStream, throwOnError: true);

        // بعد تحميل شكل الملصق الآمن، نربطه ببيانات الأنواع الحالية بدل مصدر القالب القديم.
        report.DataSource = barcodeData;
        report.DataMember = string.Empty;
        report.RequestParameters = false;
        report.DisplayName = "باركود أنواع الأثاث";
        return report;
    }
    #endregion
}

// بيانات مستقلة لكل ملصق، تشمل ترميز النوع ورقم الباركود اللذين يقرأهما القالب.
internal sealed record FurnitureBarcodeLabelRow(string TypeCode, string Barcode);
