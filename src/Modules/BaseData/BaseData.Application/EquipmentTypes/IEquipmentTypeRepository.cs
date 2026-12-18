using BaseData.Domain.EquipmentTypes;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.EquipmentTypes;

/// <summary>设备类型的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IEquipmentTypeRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<EquipmentType?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>候选项：只含启用的设备类型，<paramref name="keyword"/> 匹配编码或名称；按编码排序分页。</summary>
    Task<(IReadOnlyList<EquipmentType> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    void Add(EquipmentType item);

    void Remove(EquipmentType item);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(EquipmentType item, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编码重复（唯一索引）抛 <see cref="EquipmentTypeCodeDuplicatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_equipment_type_tenant_id_code</c> 拦下。</summary>
public sealed class EquipmentTypeCodeDuplicatedException(Exception innerException)
    : Exception("设备类型编号重复。", innerException);

/// <summary>
/// 设备类型被后续业务引用的判定（F-B08：被设备引用后不可删除，只能停用）。
/// 在设备类型用例的事务内调用。
/// </summary>
public interface IEquipmentTypeReferences
{
    Task<bool> IsReferencedAsync(Guid equipmentTypeId, CancellationToken cancellationToken);
}

/// <summary>删除时并发出现了引用（如设备刚选用了该设备类型），被外键拦下。</summary>
public sealed class EquipmentTypeReferencedException(Exception innerException)
    : Exception("设备类型已被引用。", innerException);
