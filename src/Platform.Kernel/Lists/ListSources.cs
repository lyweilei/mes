using Platform.Kernel.Schemas;

namespace Platform.Kernel.Lists;

/// <summary>
/// 按当前用户解析列表 Schema（契约 §5）：已按角色选定列表、已应用字段权限、已合并自定义字段。由动态列表（BE-010）实现。Scoped。
/// </summary>
/// <remarks>导出（BE-011，ADR 0016）按它给出的 Schema 校验请求、取导出列与表头，<c>export.enabled</c> 即导出权限。</remarks>
public interface IListSchemaProvider
{
    /// <summary>读取列表 Schema；业务对象未登记或当前用户不可见时返回 <see langword="null"/>（接口返回 404）。</summary>
    Task<ListSchema?> GetAsync(string objectCode, CancellationToken cancellationToken);
}

/// <summary>
/// 一次读取列表行的条件：与列表查询（契约 §7.4）相同的筛选与排序，但不分页。
/// 条件与排序已由调用方用 <see cref="SchemaChecker"/> 按 <see cref="Schema"/> 检查过（字段白名单、运算符、值的形式）。
/// </summary>
public sealed record ListRowQuery
{
    /// <summary>当前用户的列表 Schema；业务对象代码取 <see cref="ListSchema.ObjectCode"/>。</summary>
    public required ListSchema Schema { get; init; }

    /// <summary>筛选条件，之间为「且」。</summary>
    public required IReadOnlyList<FilterCondition> Filters { get; init; }

    /// <summary>排序，已代入 <see cref="ListSchema.DefaultSort"/>；实现总是在最后追加 <c>id</c> 作为决胜键（契约 §7.3）。</summary>
    public required IReadOnlyList<SortSpec> Sort { get; init; }

    /// <summary>需要取值的字段键（导出列）；行中只需包含这些字段的 <c>values</c> 与 <c>display</c>。</summary>
    public required IReadOnlyList<string> Fields { get; init; }

    /// <summary>最多返回的行数；<see langword="null"/> 为不限。同步导出传 <c>syncMaxRows + 1</c>，用于判断是否超限而不必另查总数。</summary>
    public int? Limit { get; init; }
}

/// <summary>
/// 列表行的数据源：按 <see cref="ListRowQuery"/> 逐行读出符合条件的记录（契约 §6.1 <see cref="RecordData"/>，
/// <c>reference</c> / <c>attachment</c> 的显示文本放在 <c>display</c>）。由动态列表（BE-010）以 Dapper 实现，
/// 导出（BE-011）与将来的异步导出任务共用。Scoped。
/// </summary>
/// <remarks>
/// 实现负责租户隔离与数据权限（在租户事务内读取，事务要覆盖整个枚举过程），以及把筛选值转换为 SQL 参数。
/// 返回的序列只枚举一次。
/// </remarks>
public interface IListRowSource
{
    /// <summary>读取行，顺序即 <see cref="ListRowQuery.Sort"/>。</summary>
    IAsyncEnumerable<RecordData> ReadAsync(ListRowQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// 列表行的数据范围（F-K07）：对象登记后，内核动态列表的查询与导出只返回可见的行；
/// <see cref="Records.RecordService{TEntity}"/> 的读取 / 修改 / 删除对范围外的记录按「不存在」处理。每个对象至多一个。
/// </summary>
public interface IListRowScope
{
    /// <summary>适用的业务对象代码。</summary>
    string ObjectCode { get; }

    /// <summary>当前用户可见的记录 ID；<see langword="null"/> 表示不受限（范围为全部）。空集表示什么都看不到。</summary>
    Task<IReadOnlySet<Guid>?> GetVisibleIdsAsync(CancellationToken cancellationToken);
}
