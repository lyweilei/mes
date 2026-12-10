using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Export;

/// <summary>导出文件中的一列。</summary>
/// <param name="Field">列表 Schema 中的字段。</param>
/// <param name="Header">表头：字段显示名（契约 §3.3）。</param>
/// <param name="WidthPx">列表 Schema 默认列的像素宽度；没有时为 <see langword="null"/>。</param>
public sealed record ExportColumn(ListFieldSchema Field, string Header, int? WidthPx);

/// <summary>校验通过的导出请求：导出列（按顺序）、筛选、排序（已代入默认排序）。</summary>
public sealed record ExportPlan(
    ListSchema Schema,
    IReadOnlyList<ExportColumn> Columns,
    IReadOnlyList<FilterCondition> Filters,
    IReadOnlyList<SortSpec> Sort);

/// <summary>按当前用户的列表 Schema 校验导出请求（契约 §7.5），得到导出计划。</summary>
public static class ExportPlanner
{
    /// <summary>
    /// 校验并生成导出计划：
    /// <list type="bullet">
    /// <item><c>export.enabled = false</c>（无导出权限）→ 403 <c>perm.function.denied</c>；</item>
    /// <item>筛选 / 排序不在白名单、值的形式不对，导出列不存在、不可导出、重复或为空 → 400 <c>common.request.invalid</c>；</item>
    /// <item>省略 <c>columns</c> 时取 Schema 默认列中可导出的字段，省略 <c>sort</c> 时取 <c>defaultSort</c>。</item>
    /// </list>
    /// </summary>
    public static Result<ExportPlan> Plan(ListSchema schema, ExportRequest request, LocaleResources texts)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(texts);

        if (!schema.Export.Enabled)
        {
            return new AppError(PermErrors.FunctionDenied, detail: $"导出未开放：{schema.ObjectCode}");
        }

        var problems = SchemaChecker.CheckExport(schema, request).ToList();
        if (request.Columns is { Count: 0 })
        {
            problems.Add("columns: must not be empty (omit it to use the default columns)");
        }

        if (problems.Count > 0)
        {
            return Invalid(problems);
        }

        var fields = schema.Fields.DistinctBy(field => field.Key).ToDictionary(field => field.Key, StringComparer.Ordinal);
        var widths = schema.Columns.DistinctBy(column => column.Key).ToDictionary(column => column.Key, column => column.Width, StringComparer.Ordinal);

        // 默认列里不可导出的字段（如附件）静默跳过：用户没有点名要它们
        var keys = request.Columns ?? [.. schema.Columns.Select(column => column.Key).Where(key => fields.TryGetValue(key, out var field) && IsExportable(field))];
        if (keys.Count == 0)
        {
            return Invalid(["columns: the default columns contain no exportable field"]);
        }

        var columns = keys
            .Select(key => fields[key])
            .Select(field => new ExportColumn(field, FieldLabels.Label(field, texts), widths.GetValueOrDefault(field.Key)))
            .ToList();

        return new ExportPlan(schema, columns, request.Filters ?? [], request.Sort ?? schema.DefaultSort ?? []);
    }

    private static bool IsExportable(ListFieldSchema field) => field.Exportable != false;

    private static AppError Invalid(IEnumerable<string> problems) =>
        new(CommonErrors.RequestInvalid, detail: "导出请求不符合列表 Schema：" + string.Join("; ", problems));
}

/// <summary>显示文本的取值规则（契约 §3.3）：文本非空时用文本（租户改名、自定义字段名称），否则取资源键的文案。</summary>
public static class FieldLabels
{
    /// <summary>字段显示名；文本与资源键都没有时退回字段键。</summary>
    public static string Label(FieldBase field, LocaleResources texts)
    {
        ArgumentNullException.ThrowIfNull(field);
        return TextOrKey(field.Label, field.LabelKey, texts) ?? field.Key;
    }

    /// <summary>选项显示名；文本与资源键都没有时退回选项值。</summary>
    public static string Label(FieldOption option, LocaleResources texts)
    {
        ArgumentNullException.ThrowIfNull(option);
        return TextOrKey(option.Label, option.LabelKey, texts) ?? option.Value;
    }

    private static string? TextOrKey(string? text, string? key, LocaleResources texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (!string.IsNullOrEmpty(text))
        {
            return text;
        }

        return key is null ? null : texts.Text(key);
    }
}
