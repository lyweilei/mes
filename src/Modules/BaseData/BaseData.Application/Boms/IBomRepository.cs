using BaseData.Domain.Boms;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Boms;

/// <summary>BOM 聚合的持久化与查询（实现在 Infrastructure，EF Core + 手写 SQL）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/> 里。</summary>
public interface IBomRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。已在事务内时复用（含审批回调加入的跨模块事务）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary><paramref name="commitWhen"/> 对结果为假（如失败的 <c>Result</c>）时回滚整个事务。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);

    /// <summary>按 ID 取 BOM（含明细行，已跟踪）；不存在或属于其他租户返回 <see langword="null"/>。</summary>
    Task<Bom?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>同一父项下该版本号是否已被占用（<paramref name="exceptBomId"/> 自己除外）。</summary>
    Task<bool> VersionExistsAsync(Guid parentMaterialId, string versionNo, Guid? exceptBomId, CancellationToken cancellationToken);

    /// <summary>同一父项下已有的版本号。</summary>
    Task<IReadOnlyList<string>> GetVersionNosAsync(Guid parentMaterialId, CancellationToken cancellationToken);

    /// <summary>按 ID 取物料（只读，不存在的不出现在结果里）。</summary>
    Task<IReadOnlyDictionary<Guid, Material>> FindMaterialsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>按 ID 取计量单位（只读）。</summary>
    Task<IReadOnlyDictionary<Guid, Unit>> FindUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// 从 <paramref name="seedMaterialIds"/> 出发，沿各物料<b>生效 BOM</b>能到达的全部「父项 → 子项」边（递归查询，已去重，数据里即便有环也会终止）。
    /// 供循环引用检测使用。
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetActiveStructureAsync(IReadOnlyCollection<Guid> seedMaterialIds, CancellationToken cancellationToken);

    /// <summary>该父项物料当前生效的 BOM（已跟踪，用于新版本生效时让旧版失效），<paramref name="exceptBomId"/> 除外。</summary>
    Task<IReadOnlyList<Bom>> FindActiveByParentAsync(Guid parentMaterialId, Guid exceptBomId, CancellationToken cancellationToken);

    /// <summary>多级展开（递归 CTE）：从 <paramref name="bomId"/> 起向下（<paramref name="quantity"/> 是根的数量基数，在第一次舍入之前就乘入累计用量），每个子项沿它自己的生效 BOM 继续，最多 <paramref name="levels"/> 层；按树的先序排列。</summary>
    Task<IReadOnlyList<BomExpandRow>> ExpandAsync(Guid bomId, int levels, decimal quantity, CancellationToken cancellationToken);

    /// <summary>
    /// 取「BOM 结构」事务级咨询锁（按租户），事务结束自动释放。让「生效前的循环引用校验」与「生效」对同一租户串行，
    /// 否则 A→B、B→A 两个草稿并发生效时，各自读到的生效图里都没有对方，会同时通过校验、形成生效的环。
    /// 必须在读取生效结构之前调用。
    /// </summary>
    Task LockStructureAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>反查：某物料被哪些 BOM 使用；<paramref name="levels"/> &gt; 1 时继续向上找使用了这些父项的 BOM（只沿生效 BOM 向上）。</summary>
    Task<(IReadOnlyList<BomWhereUsedRow> Rows, long Total)> WhereUsedAsync(Guid materialId, int levels, string? status, int page, int pageSize, CancellationToken cancellationToken);

    void Add(Bom bom);

    void Remove(Bom bom);

    void AddLine(BomLine line);

    void RemoveLine(BomLine line);

    /// <summary>以客户端带回的版本作为并发检查的原值；超出 <c>xmin</c> 范围时抛 <see cref="ConcurrencyConflictException"/>。</summary>
    void ExpectVersion(Bom bom, long version);

    /// <summary>
    /// 保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>；编码重复、版本号重复、同一父项出现第二个生效 BOM、引用的物料被并发删除
    /// 分别抛 <see cref="BomCodeDuplicatedException"/>、<see cref="BomVersionDuplicatedException"/>、<see cref="BomActiveConflictException"/>、<see cref="BomRelationViolatedException"/>。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>展开的一行（SQL 结果）。</summary>
public sealed record BomExpandRow(
    string Key, string? ParentKey, int Level, Guid BomId, int LineNo, Guid MaterialId, decimal Qty, decimal LossRate, bool IsKeyPart,
    decimal CumulativeQty, bool HasChildren, bool Truncated);

/// <summary>反查的一行（SQL 结果）。</summary>
public sealed record BomWhereUsedRow(
    int Level, Guid BomId, string BomCode, string VersionNo, string Status, Guid ParentMaterialId, string ParentMaterialCode, string ParentMaterialName,
    int LineNo, decimal Qty, decimal LossRate, bool IsKeyPart);

/// <summary>BOM 编码重复（唯一索引兜底）。</summary>
public sealed class BomCodeDuplicatedException(Exception innerException) : Exception("BOM 编码重复。", innerException);

/// <summary>同一父项下版本号重复（唯一索引兜底）。</summary>
public sealed class BomVersionDuplicatedException(Exception innerException) : Exception("BOM 版本号重复。", innerException);

/// <summary>同一父项出现第二个生效的 BOM（部分唯一索引兜底，并发生效时）。</summary>
public sealed class BomActiveConflictException(Exception innerException) : Exception("同一父项已有生效的 BOM。", innerException);

/// <summary>引用的物料在校验之后被并发删除（外键兜底）。</summary>
public sealed class BomRelationViolatedException(Exception innerException) : Exception("BOM 引用的物料不存在。", innerException);
