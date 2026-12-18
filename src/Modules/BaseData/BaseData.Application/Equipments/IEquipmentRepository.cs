using BaseData.Domain.Equipments;
using BaseData.Domain.EquipmentTypes;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Equipments;

/// <summary>设备的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IEquipmentRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<Equipment?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    Task<EquipmentType?> FindTypeAsync(Guid id, CancellationToken cancellationToken);

    void Add(Equipment item);

    void Remove(Equipment item);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(Equipment item, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编码重复（唯一索引）抛 <see cref="EquipmentCodeDuplicatedException"/>，
    /// 所选设备类型被并发删除（外键）抛 <see cref="EquipmentTypeMissingException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_equipment_tenant_id_code</c> 拦下。</summary>
public sealed class EquipmentCodeDuplicatedException(Exception innerException)
    : Exception("设备编号重复。", innerException);

/// <summary>保存时设备类型已被并发删除，被外键 <c>fk_equipment_type_id</c> 拦下。</summary>
public sealed class EquipmentTypeMissingException(Exception innerException)
    : Exception("设备类型不存在。", innerException);
