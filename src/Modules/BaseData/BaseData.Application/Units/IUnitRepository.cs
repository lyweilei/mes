using BaseData.Domain.Units;
using Platform.Kernel.Records;

namespace BaseData.Application.Units;

/// <summary>计量单位聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="IRecordStore{TEntity}.ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/> 里。</summary>
public interface IUnitRepository : IRecordStore<Unit>
{
    /// <summary>候选项：只含启用的单位，按编码排序；<paramref name="keyword"/> 匹配编码或名称。</summary>
    Task<(IReadOnlyList<Unit> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_unit_tenant_id_code</c> 拦下。</summary>
public sealed class UnitCodeDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("计量单位编码重复。", innerException);

/// <summary>
/// 计量单位对物料（F-B03，BE-115）的依赖：被物料使用的单位不可删除（<c>UnitUsage</c> 查物料表；BOM、工艺路线等后续引用方接入时扩展）。
/// 数据库外键 <c>fk_material_uom_id</c>（RESTRICT）是并发下的最后一道防线。在单位用例的事务内调用。
/// </summary>
public interface IUnitUsage
{
    Task<bool> IsUsedAsync(Guid unitId, CancellationToken cancellationToken);
}
