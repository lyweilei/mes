using System.Text.Json;

namespace Platform.Kernel.Schemas;

/// <summary>记录数据：表单回显与列表行共用（契约 §6.1）。</summary>
public sealed record RecordData
{
    /// <summary>记录 ID。</summary>
    public required Guid Id { get; init; }

    /// <summary>乐观并发版本号；列表行可省略。</summary>
    public long? Version { get; init; }

    /// <summary>按字段键路径组织的值，自定义字段位于 <c>ext</c> 对象下。</summary>
    public required IReadOnlyDictionary<string, JsonElement> Values { get; init; }

    /// <summary>reference（字符串）与 attachment（文件名数组）字段的显示文本，键为字段完整键。</summary>
    public IReadOnlyDictionary<string, JsonElement>? Display { get; init; }

    /// <summary>明细行的显示文本（契约 §6.1，1.1）：子表键 → 行 ID → 列键 → 文本。</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>? DetailDisplay { get; init; }

    /// <summary>表头引用字段所引用记录的附加属性（契约 §6.1，1.1）：字段键 → 属性名 → 值。</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? Attrs { get; init; }

    /// <summary>明细行引用列所引用记录的附加属性（契约 §6.1，1.1）：子表键 → 行 ID → 列键 → 属性名 → 值。</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>>? DetailAttrs { get; init; }
}

/// <summary>保存请求（契约 §6.2）。</summary>
public sealed record SaveRecordRequest
{
    /// <summary>修改时必填，与库中不一致返回 409。新建时省略。</summary>
    public long? Version { get; init; }

    /// <summary>字段值，结构同 <see cref="RecordData.Values"/>；formula 字段不提交。</summary>
    public required IReadOnlyDictionary<string, JsonElement> Values { get; init; }
}

/// <summary>筛选条件（契约 §7.1）。</summary>
public sealed record FilterCondition
{
    /// <summary>字段键，必须是可筛选字段。</summary>
    public required string Field { get; init; }

    /// <summary>运算符，必须在该字段的 operators 中。</summary>
    public required FilterOperator Operator { get; init; }

    /// <summary>值：单值、数组（in / notIn）、二元数组（between）；isEmpty / isNotEmpty 省略。</summary>
    public JsonElement? Value { get; init; }
}

/// <summary>排序（契约 §7.3）。</summary>
public sealed record SortSpec
{
    /// <summary>字段键，必须可排序。</summary>
    public required string Field { get; init; }

    /// <summary>方向。</summary>
    public required SortDirection Direction { get; init; }
}

/// <summary>列表查询请求（契约 §7.4）：<c>POST /api/{模块}/{资源}/query</c>。</summary>
public sealed record ListQueryRequest
{
    /// <summary>筛选条件，之间为「且」。</summary>
    public IReadOnlyList<FilterCondition>? Filters { get; init; }

    /// <summary>排序；省略时用 Schema 的 defaultSort。</summary>
    public IReadOnlyList<SortSpec>? Sort { get; init; }

    /// <summary>页码，从 1 开始，省略为 1。</summary>
    public int? Page { get; init; }

    /// <summary>每页条数，省略为 20，最大 200。</summary>
    public int? PageSize { get; init; }
}

/// <summary>列表查询响应（契约 §7.4）。</summary>
public sealed record ListQueryResponse
{
    /// <summary>当前页的行。</summary>
    public required IReadOnlyList<RecordData> Items { get; init; }

    /// <summary>符合条件的总行数。</summary>
    public required long Total { get; init; }

    /// <summary>页码。</summary>
    public required int Page { get; init; }

    /// <summary>每页条数。</summary>
    public required int PageSize { get; init; }
}

/// <summary>导出请求（契约 §7.5）：<c>POST /api/{模块}/{资源}/export</c>。</summary>
public sealed record ExportRequest
{
    /// <summary>筛选条件，同列表查询。</summary>
    public IReadOnlyList<FilterCondition>? Filters { get; init; }

    /// <summary>排序，同列表查询。</summary>
    public IReadOnlyList<SortSpec>? Sort { get; init; }

    /// <summary>导出的字段及顺序；省略用 Schema 的默认列。</summary>
    public IReadOnlyList<string>? Columns { get; init; }
}

/// <summary>
/// 字段级错误：ProblemDetails <c>errors[]</c> 的一项（契约 §8、docs/standards/04 §2）。
/// 通用规则错误的 <see cref="Code"/> 与 <see cref="MessageKey"/> 都是 <c>validation.*</c>；业务错误的资源键为 <c>error.</c> + 码。
/// </summary>
public sealed record FieldError
{
    /// <summary>字段完整键；明细子表写作 <c>lines[3].qty</c>（单元格）、<c>lines[3]</c>（整行）、<c>lines</c>（整个子表）。</summary>
    public required string Field { get; init; }

    /// <summary>错误码。</summary>
    public required string Code { get; init; }

    /// <summary>文案资源键。</summary>
    public required string MessageKey { get; init; }

    /// <summary>文案占位符参数。</summary>
    public IReadOnlyDictionary<string, JsonElement>? Args { get; init; }
}
