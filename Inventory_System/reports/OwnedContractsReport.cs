using DevExpress.XtraReports.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Inventory_System.reports;

// يربط أي قالب مصمم مسبقًا بقائمة الصفوف التي تعرضها شاشة تقارير العقود.
internal static class OwnedContractsReport
{
    #region ربط بيانات شاشة العقود بقوالب التقارير
    /// <summary>
    /// يمرر نسخة مستقلة من الصفوف إلى قالب التقرير، مع إبقاء الأعمدة والمجموعات والتنسيق
    /// كما عرّفها المصمم داخل القالب نفسه.
    /// </summary>
    internal static XtraReport LoadTemplate<T>(string templatePath, IEnumerable<T> displayedRows,
        IReadOnlyDictionary<string, string>? expressionBindings = null,
        IReadOnlyDictionary<string, string>? groupFields = null)
    {
        // نتحقق من مسار القالب والصفوف قبل تحميل التصميم إلى ذاكرة التقرير.
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);
        ArgumentNullException.ThrowIfNull(displayedRows);
        if (!File.Exists(templatePath))
            throw new FileNotFoundException("لم يُعثر على قالب التقرير المطلوب.", templatePath);

        // نقرأ نسخة من تصميم القالب، ونزيل مصدر المصمم حتى لا يُنشأ DbContext مستقل عند الطباعة.
        XDocument layout = XDocument.Load(templatePath);
        XElement root = layout.Root ?? throw new InvalidDataException("ملف قالب التقرير غير صالح.");
        root.Element("ComponentStorage")?.Remove();
        root.Attribute("DataSource")?.Remove();
        root.SetAttributeValue("DataMember", string.Empty);

        // يسمح بتبديل حقول المصدر القديم، حتى عند تغليفها بدالة تنسيق، إلى صفوف الشاشة المسطحة.
        if (expressionBindings is not null)
            foreach (XAttribute expression in root.Descendants().Attributes("Expression"))
            {
                if (expressionBindings.TryGetValue(expression.Value, out string? replacement))
                {
                    expression.Value = replacement;
                    continue;
                }

                // قوالب العداد قد تضع FormatString حول الحقل؛ نستبدل الحقل الداخلي ونبقي تركيب القالب.
                foreach (var binding in expressionBindings.OrderByDescending(item => item.Key.Length))
                    if (expression.Value.Contains(binding.Key, StringComparison.Ordinal))
                    {
                        // عند جاهزية نص الحقل بالتنسيق المطلوب نزيل غلاف التنسيق القديم الذي قد يفرض أصفارًا زائدة.
                        if (expression.Value.TrimStart().StartsWith("FormatString(", StringComparison.Ordinal)
                            && (binding.Key == "[R_powerVal]" || binding.Key == "[INS_Value]"
                                || binding.Key == "[debts_value]"))
                            expression.Value = binding.Value;
                        else
                            expression.Value = expression.Value.Replace(binding.Key, binding.Value, StringComparison.Ordinal);
                        break;
                    }
            }

        // يحوّل مفتاح التجميع القديم في تصميم المستخدم إلى مفتاح المبنى الموجود في صف الشاشة.
        if (groupFields is not null)
            foreach (XAttribute field in root.Descendants().Attributes("FieldName"))
                if (groupFields.TryGetValue(field.Value, out string? replacement))
                    field.Value = replacement;

        var template = new XtraReport();
        try
        {
            using var stream = new MemoryStream();
            layout.Save(stream);
            stream.Position = 0;
            template.LoadLayoutFromXml(stream);

            // يستخدم التقرير صفوف الجدول مباشرة، مع إبقاء مجموعات وأعمدة القالب المصمم.
            template.DataSource = displayedRows.ToList();
            template.DataMember = string.Empty;
            template.RequestParameters = false;
            return template;
        }
        catch
        {
            template.Dispose();
            throw;
        }
    }
    #endregion

    #region ربط إجماليات قوالب تقارير الفروع
    // يعيد ربط ملخصات القالب بحقول رقمية، حتى لا تجمع نصوص العرض المنسقة كنصوص.
    internal static void BindTemplateTotals(XtraReport report, string valueField, string? debtField)
    {
        foreach (Band band in report.Bands)
        {
            SummaryRunning running = band is ReportFooterBand ? SummaryRunning.Report
                : band is GroupFooterBand ? SummaryRunning.Group : SummaryRunning.None;
            if (running == SummaryRunning.None) continue;

            var labels = band.Controls.OfType<XRLabel>().ToList();
            var boundLabels = new HashSet<XRLabel>();
            foreach (var label in labels)
            {
                string expression = string.Join(" ", label.ExpressionBindings.Select(binding => binding.Expression));
                bool isDebtValue = expression.Contains("DebtValueText", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("debts_value", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("LatestDebtContribution", StringComparison.OrdinalIgnoreCase);
                bool isValue = expression.Contains("InvoiceAmountText", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("InsuranceValueText", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("ContractValueText", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("InvoiceAmount", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("InsuranceValue", StringComparison.OrdinalIgnoreCase)
                    || expression.Contains("ContractValue", StringComparison.OrdinalIgnoreCase);

                // تخفي قوالب الخدمات والتأمين أي قيمة دين قديمة، وتبقي إجمالي القيمة فقط.
                if (debtField is null && isDebtValue)
                {
                    label.Visible = false;
                    continue;
                }

                string? field = isDebtValue ? debtField : isValue ? valueField : null;
                if (field is null) continue;

                BindNumericSummary(label, field, running);
                boundLabels.Add(label);
            }

            // بعض القوالب تحفظ خانات الإجمالي فارغة بلا تعبير؛ نربطها بالتسمية المجاورة في التذييل.
            foreach (var caption in labels.Where(label => !string.IsNullOrWhiteSpace(label.Text)))
            {
                bool isDebtCaption = caption.Text.Contains("الدين", StringComparison.Ordinal);
                bool isValueCaption = caption.Text.Contains("القيمة", StringComparison.Ordinal)
                    || caption.Text.Contains("قيمة", StringComparison.Ordinal);
                if (!isDebtCaption && !isValueCaption) continue;

                XRLabel? valueLabel = FindAdjacentSummaryValue(caption, labels, boundLabels);
                if (debtField is null && isDebtCaption)
                {
                    caption.Visible = false;
                    if (valueLabel is not null) valueLabel.Visible = false;
                    continue;
                }

                string? field = isDebtCaption ? debtField : isValueCaption ? valueField : null;
                if (field is null || valueLabel is null) continue;
                BindNumericSummary(valueLabel, field, running);
                boundLabels.Add(valueLabel);
            }
        }
    }

    // يربط خانة الملخص بحقل رقمي ويجعل DevExpress يجمعه في نطاق التذييل الحالي.
    private static void BindNumericSummary(XRLabel label, string field, SummaryRunning running)
    {
        label.ExpressionBindings.Clear();
        label.DataBindings.Clear();
        label.DataBindings.Add(nameof(XRControl.Text), null, field);
        label.Summary = new XRSummary { Func = SummaryFunc.Sum, Running = running };
    }

    // يجد خانة الرقم الواقعة مباشرة إلى يسار عنوانها داخل صف التذييل نفسه.
    private static XRLabel? FindAdjacentSummaryValue(XRLabel caption, IReadOnlyList<XRLabel> labels,
        IReadOnlySet<XRLabel> boundLabels)
    {
        float captionX = caption.LocationFloat.X;
        float captionY = caption.LocationFloat.Y;
        return labels
            .Where(label => label != caption && !boundLabels.Contains(label)
                && string.IsNullOrWhiteSpace(label.Text))
            .Select(label => new
            {
                Label = label,
                HorizontalGap = Math.Abs(label.LocationFloat.X + label.SizeF.Width - captionX),
                VerticalGap = Math.Abs(label.LocationFloat.Y - captionY)
            })
            .Where(candidate => candidate.VerticalGap <= 2)
            .OrderBy(candidate => candidate.HorizontalGap)
            .Select(candidate => candidate.Label)
            .FirstOrDefault();
    }
    #endregion
}
