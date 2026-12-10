namespace BuildingBlocks.MultiTenancy;

/// <summary>
/// 租户数据实体（docs/standards/01 §5 T2）。映射到租户 schema 的实体都必须实现它：
/// 内核据此追加 EF 全局过滤器、在保存时自动填写 <see cref="TenantId"/>，并在建表时启用 RLS。
/// </summary>
/// <remarks>
/// 实现方式：<c>public Guid TenantId { get; private set; }</c>。业务代码不读写它（T1）：新建时由内核填写，之后不可修改。
/// </remarks>
public interface ITenantOwned
{
    /// <summary>所属租户，列名 <c>tenant_id</c>。</summary>
    Guid TenantId { get; }
}
