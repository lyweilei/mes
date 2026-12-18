using BaseData.Domain.EquipmentTypes;
using Platform.Kernel.Records;

namespace BaseData.Application.EquipmentTypes;

/// <summary>设备类型的持久化（实现在 Infrastructure，EF Core）。读写都要包在事务里（<see cref="IRecordStore{TEntity}"/>）。</summary>
public interface IEquipmentTypeRepository : IRecordStore<EquipmentType>
{
    /// <summary>候选项：只含启用的设备类型，<paramref name="keyword"/> 匹配编码或名称；按编码排序分页。</summary>
    Task<(IReadOnlyList<EquipmentType> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_equipment_type_tenant_id_code</c> 拦下。</summary>
public sealed class EquipmentTypeCodeDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("设备类型编号重复。", innerException);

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
