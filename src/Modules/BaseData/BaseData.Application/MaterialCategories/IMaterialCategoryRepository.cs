using BaseData.Domain.MaterialCategories;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.MaterialCategories;

/// <summary>物料分类聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IMaterialCategoryRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。异常时回滚。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<MaterialCategory?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>租户的全部分类，按编码排序。</summary>
    Task<IReadOnlyList<MaterialCategory>> ListAsync(CancellationToken cancellationToken);

    /// <summary>全部分类的「ID → 上级 ID」，用于循环判定。</summary>
    Task<IReadOnlyDictionary<Guid, Guid?>> GetParentMapAsync(CancellationToken cancellationToken);

    /// <summary>候选项：按编码排序；<paramref name="keyword"/> 匹配编码或名称。</summary>
    Task<(IReadOnlyList<MaterialCategory> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    Task<bool> HasChildrenAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>取得本租户分类树的事务级排他锁（事务结束自动释放），改上级前先加锁，避免并发修改合起来形成环。</summary>
    Task LockTreeAsync(CancellationToken cancellationToken);

    void Add(MaterialCategory category);

    void Remove(MaterialCategory category);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(MaterialCategory category, long version);

    /// <summary>
    /// 保存。并发冲突抛内核的 <see cref="ConcurrencyConflictException"/>；编码重复（唯一索引）抛 <see cref="MaterialCategoryCodeDuplicatedException"/>；
    /// 上级外键冲突抛 <see cref="MaterialCategoryRelationViolatedException"/>。都会让事务回滚，由用例在事务之外转换为错误码。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_material_category_tenant_id_code</c> 拦下。</summary>
public sealed class MaterialCategoryCodeDuplicatedException(Exception innerException)
    : Exception("物料分类编码重复。", innerException);

/// <summary>违反上级分类外键 <c>fk_material_category_parent_category_id</c>。</summary>
public sealed class MaterialCategoryRelationViolatedException(Exception innerException)
    : Exception("物料分类的上下级关系冲突。", innerException);

/// <summary>
/// 物料分类对物料（F-B03，BE-115）的依赖：有物料属于该分类时不可删除（<c>MaterialCategoryUsage</c> 查物料表）；
/// 数据库外键 <c>fk_material_category_id</c>（RESTRICT）是并发下的最后一道防线。在分类用例的事务内调用。
/// </summary>
public interface IMaterialCategoryUsage
{
    /// <summary>是否有物料属于该分类。</summary>
    Task<bool> HasMaterialsAsync(Guid categoryId, CancellationToken cancellationToken);
}
