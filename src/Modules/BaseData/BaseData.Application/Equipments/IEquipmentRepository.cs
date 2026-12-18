using BaseData.Domain.Equipments;
using BaseData.Domain.EquipmentTypes;
using Platform.Kernel.Records;

namespace BaseData.Application.Equipments;

/// <summary>设备的持久化（实现在 Infrastructure，EF Core）。读写都要包在事务里（<see cref="IRecordStore{TEntity}"/>）。</summary>
public interface IEquipmentRepository : IRecordStore<Equipment>
{
    /// <summary>读取设备类型（引用检查与显示名）；保存时所选类型被并发删除（外键）抛 <see cref="EquipmentTypeMissingException"/>。</summary>
    Task<EquipmentType?> FindTypeAsync(Guid id, CancellationToken cancellationToken);

}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_equipment_tenant_id_code</c> 拦下。</summary>
public sealed class EquipmentCodeDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("设备编号重复。", innerException);

/// <summary>保存时设备类型已被并发删除，被外键 <c>fk_equipment_type_id</c> 拦下。</summary>
public sealed class EquipmentTypeMissingException(Exception innerException)
    : Exception("设备类型不存在。", innerException);
