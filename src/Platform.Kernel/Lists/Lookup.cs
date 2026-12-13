using System.Text.Json;

namespace Platform.Kernel.Lists;

/// <summary>引用字段的候选项（契约 §3.4 <c>lookupUrl</c> 的响应项）。</summary>
public sealed record LookupItem
{
    public required Guid Id { get; init; }

    /// <summary>显示文本。</summary>
    public required string Label { get; init; }

    /// <summary>被引用记录的附加属性（契约 §3.4，1.1），供 <c>fill</c> 带出与 <c>quantity.unitFrom</c> 舍入使用；用不到时省略。</summary>
    public IReadOnlyDictionary<string, JsonElement>? Attrs { get; init; }
}

/// <summary>候选项查询结果：<c>{ items: [{ id, label, attrs? }], total, page, pageSize }</c>（契约 §3.4）。只返回启用的记录。</summary>
public sealed record LookupResponse
{
    public required IReadOnlyList<LookupItem> Items { get; init; }

    public required long Total { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }
}

/// <summary>
/// 引用字段显示文本的解析（契约 §6.1 <c>display</c>）：模块为自己被引用的业务对象实现（如物料分类、计量单位），
/// 动态列表与导出据此把引用字段的 ID 换成显示名。已停用的记录也照常返回名称。在调用方的租户上下文内执行。
/// </summary>
public interface IReferenceDisplayResolver
{
    /// <summary>被引用的业务对象代码（与 <c>ReferenceOptions.ObjectCode</c> 对应）。</summary>
    string ObjectCode { get; }

    /// <summary>按 ID 取显示名；不存在的 ID 不出现在结果里。</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
