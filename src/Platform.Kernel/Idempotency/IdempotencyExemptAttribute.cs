using Microsoft.AspNetCore.Builder;

namespace Platform.Kernel.Idempotency;

/// <summary>
/// 标注不做幂等处理的写方法端点（ADR 0018）。默认每个访问租户数据的 POST / PUT / PATCH / DELETE 端点都按
/// <c>X-Request-Id</c> 幂等；只读的 POST（列表查询 <c>…/query</c>、导出 <c>…/export</c>，ADR 0004 #1）应豁免，
/// 免得重复请求重放旧结果、大响应被保存。
/// </summary>
/// <remarks>新增豁免必须写明理由，评审时逐条确认（docs/standards/03）。</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class IdempotencyExemptAttribute : Attribute
{
    public IdempotencyExemptAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>为什么这个端点不需要幂等。</summary>
    public string Reason { get; }
}

/// <summary>幂等豁免的装配扩展。</summary>
public static class IdempotencyExemptExtensions
{
    /// <summary>声明端点不做幂等处理（只读的 POST 等）。<paramref name="reason"/> 必填。</summary>
    public static TBuilder WithoutIdempotency<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var metadata = new IdempotencyExemptAttribute(reason);
        builder.Add(endpoint => endpoint.Metadata.Add(metadata));
        return builder;
    }
}
