using BaseData.Domain.Materials;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Routings;

/// <summary>工艺路线聚合（表头 + 适用物料 + 工序行）的持久化与查询（实现在 Infrastructure）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/> 里。</summary>
public interface IRoutingRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。已在事务内时复用（含审批回调加入的跨模块事务）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary><paramref name="commitWhen"/> 对结果为假（如失败的 <c>Result</c>）时回滚整个事务。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);

    /// <summary>按 ID 取工艺路线（含适用物料与工序行，已跟踪）；不存在或属于其他租户返回 <see langword="null"/>。</summary>
    Task<Routing?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>同一版本链的全部版本（含适用物料与工序行，未跟踪）。</summary>
    Task<IReadOnlyList<Routing>> FindByLineageAsync(Guid lineageId, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>同一版本链下该版本号是否已被占用（<paramref name="exceptRoutingId"/> 自己除外）。</summary>
    Task<bool> VersionExistsAsync(Guid lineageId, string versionNo, Guid? exceptRoutingId, CancellationToken cancellationToken);

    /// <summary>同一版本链下已有的版本号。</summary>
    Task<IReadOnlyList<string>> GetVersionNosAsync(Guid lineageId, CancellationToken cancellationToken);

    /// <summary>按 ID 取物料（只读，不存在的不出现在结果里）。</summary>
    Task<IReadOnlyDictionary<Guid, Material>> FindMaterialsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>按 ID 取工序（只读，不存在的不出现在结果里）。</summary>
    Task<IReadOnlyDictionary<Guid, Process>> FindProcessesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>同一版本链里当前生效的路线（已跟踪，用于新版本生效时让旧版失效），<paramref name="exceptRoutingId"/> 除外。</summary>
    Task<IReadOnlyList<Routing>> FindActiveByLineageAsync(Guid lineageId, Guid exceptRoutingId, CancellationToken cancellationToken);

    /// <summary>
    /// 这些物料目前已在<b>其他版本链</b>的生效路线里出现的情况（同一版本链的旧版会在生效时自动失效，不算冲突）。
    /// </summary>
    Task<IReadOnlyList<RoutingMaterialConflict>> FindMaterialConflictsAsync(IReadOnlyCollection<Guid> materialIds, Guid lineageId, CancellationToken cancellationToken);

    /// <summary>某物料当前生效的路线 ID（没有则 <see langword="null"/>）。</summary>
    Task<Guid?> FindActiveIdByMaterialAsync(Guid materialId, CancellationToken cancellationToken);

    void Add(Routing routing);

    void Remove(Routing routing);

    void AddMaterial(RoutingMaterial row);

    void RemoveMaterial(RoutingMaterial row);

    void AddStep(RoutingStep row);

    void RemoveStep(RoutingStep row);

    /// <summary>以客户端带回的版本作为并发检查的原值；超出 <c>xmin</c> 范围时抛 <see cref="ConcurrencyConflictException"/>。</summary>
    void ExpectVersion(Routing routing, long version);

    /// <summary>
    /// 保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>；编码重复、版本号重复、同一版本链或同一物料出现第二个生效路线、引用的物料 / 工序被并发删除
    /// 分别抛 <see cref="RoutingCodeDuplicatedException"/>、<see cref="RoutingVersionDuplicatedException"/>、<see cref="RoutingActiveConflictException"/>、<see cref="RoutingRelationViolatedException"/>。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>物料已在另一条生效路线里。</summary>
public sealed record RoutingMaterialConflict(Guid MaterialId, Guid RoutingId, string RoutingCode);

/// <summary>工艺路线编码重复（唯一索引兜底）。</summary>
public sealed class RoutingCodeDuplicatedException(Exception innerException) : Exception("工艺路线编码重复。", innerException);

/// <summary>同一版本链下版本号重复（唯一索引兜底）。</summary>
public sealed class RoutingVersionDuplicatedException(Exception innerException) : Exception("工艺路线版本号重复。", innerException);

/// <summary>同一版本链或同一物料出现第二个生效的工艺路线（部分唯一索引兜底，并发生效时）。</summary>
public sealed class RoutingActiveConflictException(Exception innerException) : Exception("同一物料或同一路线已有生效的工艺路线。", innerException);

/// <summary>引用的物料或工序在校验之后被并发删除（外键兜底）。</summary>
public sealed class RoutingRelationViolatedException(Exception innerException) : Exception("工艺路线引用的物料或工序不存在。", innerException);
