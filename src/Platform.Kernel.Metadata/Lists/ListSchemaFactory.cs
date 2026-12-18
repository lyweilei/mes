using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Lists;

/// <summary>
/// 字段清单 → 列表 Schema（契约 §5，ADR 0015）。只依据 <see cref="IObjectFieldProvider"/> 给出的字段，不读其他元数据。
/// 列表配置（列宽、冻结列、默认排序、公共视图）的租户设置尚未实现，先按约定生成默认值。
/// </summary>
internal static class ListSchemaFactory
{
    /// <summary>可选的每页条数（docs/standards/01 §6：默认 20，最大 200）。</summary>
    public static readonly IReadOnlyList<int> PageSizes = [20, 50, 100, SchemaContract.MaxPageSize];

    /// <summary>同步导出的行数上限，超过时进入任务中心（契约 §7.5，F-K09）。</summary>
    public const int ExportSyncMaxRows = 5000;

    /// <summary>默认列表代码：<c>{对象代码}.default</c>（按角色分配列表配置后再扩展）。</summary>
    public static string ListCodeOf(string objectCode) => objectCode + ".default";

    public static ListSchema Create(ObjectFieldSet fieldSet)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);

        var fields = fieldSet.Fields.Where(IsListed).Select(ToListField).ToList();
        var visible = fieldSet.Fields.Where(field => field.ListVisible && IsListed(field)).ToList();

        // 默认排序：第一个可排序的预置字段升序（物料即编码）；后端总会再追加 id 作为决胜键
        var defaultSortField = fields.FirstOrDefault(field => field.Source == FieldSource.System && field.Sortable == true)
            ?? fields.FirstOrDefault(field => field.Sortable == true);

        return new ListSchema
        {
            SchemaVersion = SchemaContract.Version,
            ObjectCode = fieldSet.ObjectCode,
            ListCode = ListCodeOf(fieldSet.ObjectCode),
            Revision = fieldSet.Revision,
            Fields = fields,
            Columns = [.. visible.Select(field => new ListColumn { Key = field.Key })],
            DefaultSort = defaultSortField is null
                ? null
                : [new SortSpec { Field = defaultSortField.Key, Direction = SortDirection.Asc }],
            PageSizes = PageSizes,
            DefaultPageSize = SchemaContract.DefaultPageSize,
            Export = new ExportOptions { Enabled = true, SyncMaxRows = ExportSyncMaxRows },
        };
    }

    /// <summary>
    /// 进入列表 Schema 的字段：可在列表显示或可筛选的（契约 §5.1）。引用字段需带引用配置（预置引用字段有，BE-115）；
    /// 计算字段需要 <c>formula</c> 配置，字段清单目前不携带（BE-110），暂不列出。
    /// </summary>
    private static bool IsListed(ObjectField field) =>
        (field.ListVisible || field.Filterable) && field.Type != FieldType.Formula && (field.Type is not (FieldType.Reference or FieldType.MultiReference) || field.Reference is not null);

    private static ListFieldSchema ToListField(ObjectField field) => new()
    {
        Key = field.Key,
        Type = field.Type,
        Source = field.Source,
        LabelKey = field.LabelKey,
        Label = field.Label,
        Help = field.Help,
        Options = field.Options,
        Reference = field.Reference,
        Scale = field.Type == FieldType.Decimal ? field.Scale : null,
        Sortable = FilterOperatorMatrix.IsSortable(field.Type) ? true : null,
        Filterable = field.Filterable ? true : null,
        Operators = field.Filterable ? FilterOperatorMatrix.ByType[field.Type] : null,
        Exportable = field.Exportable ? null : false,
    };
}
