namespace Platform.Kernel.Schemas;

/// <summary>列表 Schema（契约 §5）：列、筛选、排序、分页与导出。</summary>
public sealed record ListSchema
{
    /// <summary>契约版本，见 <see cref="SchemaContract.Version"/>。</summary>
    public required string SchemaVersion { get; init; }

    /// <summary>业务对象代码。</summary>
    public required string ObjectCode { get; init; }

    /// <summary>列表代码。</summary>
    public required string ListCode { get; init; }

    /// <summary>元数据修订号（不透明）。</summary>
    public required string Revision { get; init; }

    /// <summary>当前用户可见、可作为列或筛选条件的全部字段。</summary>
    public required IReadOnlyList<ListFieldSchema> Fields { get; init; }

    /// <summary>默认视图的列，按显示顺序。</summary>
    public required IReadOnlyList<ListColumn> Columns { get; init; }

    /// <summary>请求未指定排序时使用。</summary>
    public IReadOnlyList<SortSpec>? DefaultSort { get; init; }

    /// <summary>可选的每页条数，均不超过 200。</summary>
    public required IReadOnlyList<int> PageSizes { get; init; }

    /// <summary>默认每页条数，必须在 <see cref="PageSizes"/> 中。</summary>
    public required int DefaultPageSize { get; init; }

    /// <summary>导出配置。</summary>
    public required ExportOptions Export { get; init; }
}

/// <summary>列表字段（契约 §5.1）。</summary>
public sealed record ListFieldSchema : FieldBase
{
    /// <summary>可排序。省略为 false。</summary>
    public bool? Sortable { get; init; }

    /// <summary>可筛选。省略为 false。</summary>
    public bool? Filterable { get; init; }

    /// <summary>允许的运算符，第一项为默认；必须是运算符矩阵的子集。</summary>
    public IReadOnlyList<FilterOperator>? Operators { get; init; }

    /// <summary>可导出。省略为 true。</summary>
    public bool? Exportable { get; init; }
}

/// <summary>列（契约 §5.2）。</summary>
public sealed record ListColumn
{
    /// <summary>字段键。</summary>
    public required string Key { get; init; }

    /// <summary>像素宽度，省略为自适应。</summary>
    public int? Width { get; init; }

    /// <summary>冻结位置，省略为不冻结。</summary>
    public ColumnFixed? Fixed { get; init; }
}

/// <summary>导出配置（契约 §7.5）。</summary>
public sealed record ExportOptions
{
    /// <summary>是否允许导出（含导出权限）。</summary>
    public required bool Enabled { get; init; }

    /// <summary>不超过此行数时同步返回文件，超过则进入任务中心异步生成。</summary>
    public required int SyncMaxRows { get; init; }
}

/// <summary>列表视图：列 + 筛选 + 排序（契约 §5.3）。</summary>
public sealed record ListView
{
    /// <summary>视图 ID。</summary>
    public required Guid Id { get; init; }

    /// <summary>视图名称（用户录入）。</summary>
    public required string Name { get; init; }

    /// <summary>个人 / 公共。</summary>
    public required ListViewScope Scope { get; init; }

    /// <summary>列。</summary>
    public required IReadOnlyList<ListColumn> Columns { get; init; }

    /// <summary>筛选条件（且）。</summary>
    public IReadOnlyList<FilterCondition>? Filters { get; init; }

    /// <summary>排序。</summary>
    public IReadOnlyList<SortSpec>? Sort { get; init; }
}
