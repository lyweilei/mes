using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Units;

/// <summary>计量单位聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IUnitRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。异常时回滚。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<Unit?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>租户的全部单位，按编码排序。</summary>
    Task<IReadOnlyList<Unit>> ListAsync(CancellationToken cancellationToken);

    /// <summary>候选项：只含启用的单位，按编码排序；<paramref name="keyword"/> 匹配编码或名称。</summary>
    Task<(IReadOnlyList<Unit> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(Unit unit);

    void Remove(Unit unit);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(Unit unit, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>；编码重复（唯一索引）抛 <see cref="UnitCodeDuplicatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_unit_tenant_id_code</c> 拦下。</summary>
public sealed class UnitCodeDuplicatedException(Exception innerException)
    : Exception("计量单位编码重复。", innerException);

/// <summary>
/// 计量单位对物料（F-B03，BE-115）的依赖：被物料使用的单位不可删除（<c>UnitUsage</c> 查物料表；BOM、工艺路线等后续引用方接入时扩展）。
/// 数据库外键 <c>fk_material_uom_id</c>（RESTRICT）是并发下的最后一道防线。在单位用例的事务内调用。
/// </summary>
public interface IUnitUsage
{
    Task<bool> IsUsedAsync(Guid unitId, CancellationToken cancellationToken);
}
