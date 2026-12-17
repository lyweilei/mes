using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Materials;

/// <summary>物料聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/> 里。</summary>
public interface IMaterialRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。异常时回滚。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary><paramref name="commitWhen"/> 对结果为假（如失败的 <c>Result</c>）时回滚整个事务（整批导入用）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);

    Task<Material?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>物料分类（用于校验引用并取编码规则的分类段）。</summary>
    Task<MaterialCategory?> FindCategoryAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>计量单位（用于校验引用与启用状态）。</summary>
    Task<Unit?> FindUnitAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>候选项：只含启用的物料，<paramref name="keyword"/> 匹配编码、名称或规格，可按物料属性筛选；按编码排序分页。</summary>
    Task<(IReadOnlyList<Material> Items, long Total)> LookupAsync(string? keyword, string? materialType, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>按 ID 取计量单位（只读）。</summary>
    Task<IReadOnlyDictionary<Guid, Unit>> FindUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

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

/// <summary>违反分类或计量单位外键（引用的记录在校验之后被并发删除）。</summary>
public sealed class MaterialRelationViolatedException(Exception innerException)
    : Exception("物料引用的分类或计量单位不存在。", innerException);

/// <summary>
/// 物料被后续业务引用的判定（F-B03：BOM、工艺路线、业务单据引用后不可改计量单位）。BOM / 工艺路线（M2）上线前默认没有引用；
/// 对应模块接入时替换默认实现。在物料用例的事务内调用。
/// </summary>
public interface IMaterialReferences
{
    Task<bool> IsReferencedAsync(Guid materialId, CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_material_tenant_id_code</c> 拦下。</summary>
public sealed class MaterialCodeDuplicatedException(Exception innerException)
    : Exception("物料编码重复。", innerException);
