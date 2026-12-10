namespace BuildingBlocks.Concurrency;

/// <summary>
/// 走乐观并发的实体（docs/standards/01 §6、06 §5，ADR 0018）：<see cref="Version"/> 映射为 PostgreSQL 系统列 <c>xmin</c>，
/// 由数据层自动配置为并发令牌，不另建版本号列。
/// </summary>
/// <remarks>
/// 实现方式：<c>public uint Version { get; private set; }</c>，领域代码不写它。修改时以客户端带回的版本作为原值
/// （<c>TenantDbContext.ExpectVersion</c>），不一致时保存抛出 <see cref="ConcurrencyConflictException"/>。
/// </remarks>
public interface IVersioned
{
    /// <summary>乐观并发版本（<c>xmin</c>），在 API 中即契约 §6 的 <c>version</c>。</summary>
    uint Version { get; }
}
