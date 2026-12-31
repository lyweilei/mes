using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Importing;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>导入文件中的一列。</summary>
/// <param name="Field">对应的表单字段。</param>
/// <param name="Header">文件表头：字段显示名（契约 §3.3），同一工作表内重名时追加字段键。</param>
/// <param name="Required">文件中必须有这一列且每行必填（字段必填，或是关联键）。</param>
internal sealed record ImportColumn(FormFieldSchema Field, string Header, bool Required);

/// <summary>导入文件中的一个工作表：主表，或一个明细子表。</summary>
/// <param name="Key">子表键；主表为 <see langword="null"/>。</param>
/// <param name="Name">工作表名。</param>
/// <param name="LinkHeader">明细表第一列（关联键）的表头；主表为 <see langword="null"/>。</param>
/// <param name="Columns">字段列，按表单顺序。</param>
/// <param name="Detail">明细子表的表单定义（行数限制）；主表为 <see langword="null"/>。</param>
internal sealed record ImportSheet(string? Key, string Name, string? LinkHeader, IReadOnlyList<ImportColumn> Columns, FormDetail? Detail);

/// <summary>某个对象在当前租户、当前用户下的导入计划：工作表与列。</summary>
internal sealed record ImportPlan(ImportObjectDefinition Definition, string Title, ImportSheet Main, IReadOnlyList<ImportSheet> Details)
{
    /// <summary>主表中的关联键列；没有声明关联键时为 <see langword="null"/>。</summary>
    public ImportColumn? KeyColumn => Definition.KeyField is null ? null : Main.Columns.FirstOrDefault(column => column.Field.Key == Definition.KeyField);

    public IEnumerable<ImportSheet> Sheets => Details.Prepend(Main).OrderBy(sheet => sheet.Key is null ? 0 : 1);
}

/// <summary>
/// 由新建表单 Schema 生成导入计划（ADR 0071 #2）：已应用字段权限（隐藏的字段没有列、只读的字段不导入），
/// 与页面新建同一套字段与校验规则；附件、计算字段不可导入。
/// </summary>
internal static class ImportPlanner
{
    /// <summary>Excel 工作表名的长度上限。</summary>
    private const int MaxSheetNameLength = Export.ListExcelWriter.MaxSheetNameLength;

    public static ImportPlan Build(ImportObjectDefinition definition, FormSchema schema, string title, LocaleResources texts)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(texts);

        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var mainName = UniqueSheetName(title, usedNames);
        var excluded = definition.ExcludedFields.ToHashSet(StringComparer.Ordinal);
        var mainColumns = Columns(schema.Fields, excluded, definition.KeyField, texts, null);
        var main = new ImportSheet(null, mainName, null, mainColumns, null);

        // 关联键列：有明细时它必须出现在主表（即使字段本身在新建表单里只读或被排除）
        var details = new List<ImportSheet>();
        var keyColumn = definition.KeyField is null ? null : mainColumns.FirstOrDefault(column => column.Field.Key == definition.KeyField);
        foreach (var detail in schema.Details ?? [])
        {
            if (detail.Readonly == true || keyColumn is null)
            {
                continue;
            }

            var name = UniqueSheetName(detail.Title ?? (detail.TitleKey is null ? detail.Key : texts.Text(detail.TitleKey)), usedNames);
            var columns = Columns(detail.Fields, excluded, null, texts, keyColumn.Header);
            details.Add(new ImportSheet(detail.Key, name, keyColumn.Header, columns, detail));
        }

        return new ImportPlan(definition, title, main, details);
    }

    /// <summary>表头文本里去掉必填标记「*」后的部分。</summary>
    public static string NormalizeHeader(string? header)
    {
        var text = (header ?? string.Empty).Trim();
        return text.TrimEnd('*', '＊').Trim();
    }

    /// <summary>模板与回执里写出的表头：必填列带「*」。</summary>
    public static string DisplayHeader(ImportColumn column) => column.Required ? column.Header + "*" : column.Header;

    private static List<ImportColumn> Columns(IReadOnlyList<FormFieldSchema> fields, HashSet<string> excluded, string? keyField, LocaleResources texts, string? reservedHeader)
    {
        var chosen = fields
            .Where(field => field.Key == keyField || (field.Readonly != true && !excluded.Contains(field.Key)))
            .Where(field => field.EffectiveType is not (FieldType.Attachment or FieldType.Image or FieldType.Formula) && field.Type != FieldType.Formula)
            .ToList();

        var labels = chosen.Select(field => FieldLabels.Label(field, texts)).ToList();
        var duplicated = labels.GroupBy(label => label, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var columns = new List<ImportColumn>(chosen.Count);
        for (var index = 0; index < chosen.Count; index++)
        {
            var field = chosen[index];
            var header = duplicated.Contains(labels[index]) || labels[index] == reservedHeader ? $"{labels[index]}({field.Key})" : labels[index];
            columns.Add(new ImportColumn(field, header, field.Required == true || field.Key == keyField));
        }

        return columns;
    }

    internal static string UniqueSheetName(string title, HashSet<string> used)
    {
        var baseName = Export.ListExcelWriter.SheetName(title);
        var name = baseName;
        for (var index = 2; !used.Add(name); index++)
        {
            var suffix = "_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            name = (baseName.Length + suffix.Length > MaxSheetNameLength ? baseName[..(MaxSheetNameLength - suffix.Length)] : baseName) + suffix;
        }

        return name;
    }
}
