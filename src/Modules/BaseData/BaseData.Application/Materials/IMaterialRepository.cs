using BaseData.Domain.Materials;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Materials;

/// <summary>物料聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IMaterialRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。异常时回滚。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<Material?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(Material material);

    void Remove(Material material);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）；超出 <c>xmin</c> 范围时抛 <see cref="ConcurrencyConflictException"/>。</summary>
    void ExpectVersion(Material material, long version);

    /// <summary>
    /// 保存。并发冲突抛内核的 <see cref="ConcurrencyConflictException"/>，编码重复（唯一索引）抛 <see cref="MaterialCodeDuplicatedException"/>；
    /// 两者都会让事务回滚，由用例在事务之外转换为错误码。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_material_tenant_id_code</c> 拦下。</summary>
public sealed class MaterialCodeDuplicatedException(Exception innerException)
    : Exception("物料编码重复。", innerException);
