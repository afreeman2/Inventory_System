using DevExpress.XtraReports.UI;

namespace Inventory_System.reports;

internal static class PremisesReportLabels
{
    #region مسميات نوع المبنى في قوالب التقارير
    // يحدّث الكلمات الثابتة داخل القالب مع الإبقاء على تصميمه وحقول بياناته كما هي.
    internal static void SetBuildingKind(XtraReport report, bool rented)
    {
        string source = "المملوكة";
        string target = rented ? "المؤجرة" : source;
        if (!rented) return;

        foreach (Band band in report.Bands)
            foreach (XRControl control in band.Controls)
                ReplaceLabelText(control, source, target);
    }

    // يعبر العناصر المتداخلة كي تتحدث التسميات سواء كانت في الرأس أو تفاصيل التقرير.
    private static void ReplaceLabelText(XRControl control, string source, string target)
    {
        if (control is XRLabel label && label.Text.Contains(source, StringComparison.Ordinal))
            label.Text = label.Text.Replace(source, target, StringComparison.Ordinal);

        foreach (XRControl child in control.Controls)
            ReplaceLabelText(child, source, target);
    }
    #endregion
}
