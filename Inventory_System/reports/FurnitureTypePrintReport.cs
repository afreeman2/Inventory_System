using System.Drawing;
using DevExpress.Drawing;
using DevExpress.XtraPrinting;
using DevExpress.XtraPrinting.BarCode;
using DevExpress.XtraReports.UI;
using Inventory_System.Furniture;
using System.IO;

namespace Inventory_System.reports;

// يجهز قائمة أنواع الأثاث من القالب الأصلي، ويجهز باركود الأنواع للطباعة عبر DevExpress.
internal static class FurnitureTypePrintReport
{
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
    // ينشئ ملصقًا لكل نوع، ويضع الاسم والباركود النصي أسفل الرمز لتسهيل المطابقة.
    public static XtraReport CreateBarcodes(IEnumerable<FurnitureBarcodeLabelRow> rows)
    {
        var report = new XtraReport
        {
            DisplayName = "باركود أنواع الأثاث",
            PaperKind = DevExpress.Drawing.Printing.DXPaperKind.A4,
            Margins = new DXMargins(35, 35, 28, 28),
            DataSource = rows.ToList(),
            RequestParameters = false,
            Font = new Font("Segoe UI", 9f)
        };
        // يحجز كل سجل صفحة طباعة مستقلة مثل حلقة PrintDocument القديمة.
        var detail = new DetailBand { HeightF = 108, KeepTogether = true, PageBreak = PageBreak.AfterBandExceptLastEntry };
        report.Bands.Add(detail);
        var barcode = new XRBarCode
        {
            Name = "FurnitureTypeBarcode",
            BoundsF = new RectangleF(190, 16, 450, 50),
            Symbology = new Code128Generator(),
            // ارتفاع الرمز 50 وحدة كما في RenderBarcodeInfoToGraphics القديمة.
            ShowText = false,
            TextAlignment = TextAlignment.MiddleCenter,
            AutoModule = false,
            Module = 2f,
            Padding = new PaddingInfo(0, 0, 0, 0)
        };
        barcode.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", nameof(XRBarCode.Text), "[Barcode]"));
        detail.Controls.Add(barcode);
        var code = new XRLabel
        {
            Name = "FurnitureTypeBarcodeText",
            BoundsF = new RectangleF(35, 76, 760, 13),
            Font = new Font("Courier New", 8f, FontStyle.Bold),
            TextAlignment = TextAlignment.MiddleCenter,
            RightToLeft = DevExpress.XtraReports.UI.RightToLeft.No,
            CanGrow = false
        };
        code.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", nameof(XRLabel.Text), "[Barcode]"));
        detail.Controls.Add(code);
        var name = new XRLabel
        {
            Name = "FurnitureTypeName",
            // مسافة الاسم عن رقم الباركود وحدتان وخط Arial بحجم 8 مثل القالب القديم.
            BoundsF = new RectangleF(35, 91, 760, 13),
            Font = new Font("Arial", 8f, FontStyle.Bold),
            TextAlignment = TextAlignment.MiddleCenter,
            RightToLeft = DevExpress.XtraReports.UI.RightToLeft.Yes,
            CanGrow = false
        };
        name.ExpressionBindings.Add(new ExpressionBinding("BeforePrint", nameof(XRLabel.Text), "[Name]"));
        detail.Controls.Add(name);
        return report;
    }
    #endregion
}

// شكل صف مستقل يقدمه مصدر بيانات DevExpress إلى ملصق الباركود.
internal sealed record FurnitureBarcodeLabelRow(string Name, string Barcode);
