using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>
/// 导入模板（F-K09）：每个工作表一行表头（必填列带「*」），主表在前、明细表随后，最后是「填写说明」工作表，
/// 逐列说明是否必填与填写格式。表头与导出一致（字段显示名），所以导出的文件稍作修改即可重新导入。
/// </summary>
internal static class ImportTemplateBuilder
{
    public static async Task<byte[]> BuildAsync(ImportPlan plan, ImportMessages messages, LocaleResources texts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(texts);

        var sheets = new List<WorkbookSheet>();
        foreach (var sheet in plan.Sheets)
        {
            var headers = new List<string>();
            if (sheet.LinkHeader is not null)
            {
                headers.Add(sheet.LinkHeader + "*");
            }

            headers.AddRange(sheet.Columns.Select(ImportPlanner.DisplayHeader));
            sheets.Add(new WorkbookSheet(sheet.Name, headers, []));
        }

        sheets.Add(Instructions(plan, messages, texts));

        using var stream = new MemoryStream();
        await ImportWorkbook.WriteAsync(stream, sheets, cancellationToken).ConfigureAwait(false);
        return stream.ToArray();
    }

    private static WorkbookSheet Instructions(ImportPlan plan, ImportMessages messages, LocaleResources texts)
    {
        var rows = new List<IReadOnlyList<string?>>();
        foreach (var sheet in plan.Sheets)
        {
            if (sheet.LinkHeader is not null)
            {
                rows.Add([sheet.Name, sheet.LinkHeader, messages.Format("common.value.yes"), messages.Format("ui.kernel.import.hint.link", ("sheet", plan.Main.Name))]);
            }

            foreach (var column in sheet.Columns)
            {
                rows.Add([sheet.Name, column.Header, messages.Format(column.Required ? "common.value.yes" : "common.value.no"), Hint(column.Field, messages, texts)]);
            }
        }

        var sheetName = ImportPlanner.UniqueSheetName(messages.Format("ui.kernel.import.template.instructions"), plan.Sheets.Select(sheet => sheet.Name).ToHashSet(StringComparer.Ordinal));
        return new WorkbookSheet(
            sheetName,
            [
                messages.Format("ui.kernel.import.template.sheet"),
                messages.Format("ui.kernel.import.template.column"),
                messages.Format("ui.kernel.import.template.required"),
                messages.Format("ui.kernel.import.template.format"),
            ],
            rows);
    }

    private static string Hint(FormFieldSchema field, ImportMessages messages, LocaleResources texts)
    {
        var options = string.Join(Export.ExportValueFormatter.ListSeparator, (field.Options ?? []).Where(option => option.Disabled != true).Select(option => FieldLabels.Label(option, texts)));
        return field.EffectiveType switch
        {
            FieldType.Text or FieldType.Textarea => field.Rules?.MaxLength is { } max
                ? messages.Format("ui.kernel.import.hint.text_max", ("max", max))
                : messages.Format("ui.kernel.import.hint.text"),
            FieldType.Integer => messages.Format("ui.kernel.import.hint.integer"),
            FieldType.Decimal or FieldType.Money => messages.Format("ui.kernel.import.hint.decimal", ("scale", field.Scale ?? 6)),
            FieldType.Date => messages.Format("ui.kernel.import.hint.date"),
            FieldType.DateTime => messages.Format("ui.kernel.import.hint.datetime"),
            FieldType.Select => messages.Format("ui.kernel.import.hint.select", ("options", options)),
            FieldType.MultiSelect => messages.Format("ui.kernel.import.hint.multi_select", ("options", options)),
            FieldType.Switch => messages.Format("ui.kernel.import.hint.switch"),
            FieldType.Reference => messages.Format("ui.kernel.import.hint.reference"),
            FieldType.MultiReference => messages.Format("ui.kernel.import.hint.multi_reference"),
            _ => string.Empty,
        };
    }
}
