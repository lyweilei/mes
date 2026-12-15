using BaseData.Domain.DefectItems;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.DefectItems;

/// <summary>不良品项的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IDefectItemRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<DefectItem?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>候选项：只含启用的不良品项，<paramref name="keyword"/> 匹配编码或名称；按编码排序分页。</summary>
    Task<(IReadOnlyList<DefectItem> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    void Add(DefectItem item);

    void Remove(DefectItem item);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(DefectItem item, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编码重复（唯一索引）抛 <see cref="DefectItemCodeDuplicatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_defect_item_tenant_id_code</c> 拦下。</summary>
public sealed class DefectItemCodeDuplicatedException(Exception innerException)
    : Exception("不良品项编号重复。", innerException);

/// <summary>
/// 不良品项被后续业务引用的判定（F-B11：被工序引用或已在报工中使用后不可删除，只能停用）。工序（BE-209）与报工上线前默认没有引用；
/// 对应模块接入时替换默认实现。在不良品项用例的事务内调用。
/// </summary>
public interface IDefectItemReferences
{
    Task<bool> IsReferencedAsync(Guid defectItemId, CancellationToken cancellationToken);
}

/// <summary>删除时并发出现了引用（如工序刚保存了该不良品项），被外键拦下。</summary>
public sealed class DefectItemReferencedException(Exception innerException)
    : Exception("不良品项已被引用。", innerException);
