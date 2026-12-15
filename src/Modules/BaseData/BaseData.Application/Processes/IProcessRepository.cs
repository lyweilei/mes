using BaseData.Domain.DefectItems;
using BaseData.Domain.Processes;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Processes;

/// <summary>工序聚合（表头 + 报工用户 + 不良品项）的持久化。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IProcessRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary>按 ID 取工序（含两个子表，已跟踪）。</summary>
    Task<Process?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>候选项：只含启用的工序，<paramref name="keyword"/> 匹配编号或名称；按编号排序分页。</summary>
    Task<(IReadOnlyList<Process> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>报工用户候选：只含启用的用户（含租户管理员），<paramref name="keyword"/> 匹配姓名或账号；按账号排序分页。不受数据范围限制（只返回 ID 与姓名）。</summary>
    Task<(IReadOnlyList<ProcessUserRef> Items, long Total)> LookupUsersAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>按 ID 取用户的名称与启用状态（只含存在的）。</summary>
    Task<IReadOnlyDictionary<Guid, ProcessUserRef>> FindUsersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>按 ID 取不良品项（只含存在的）。</summary>
    Task<IReadOnlyDictionary<Guid, DefectItem>> FindDefectItemsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(Process process);

    void Remove(Process process);

    void AddReportUser(ProcessReportUser row);

    void RemoveReportUser(ProcessReportUser row);

    void AddDefectItem(ProcessDefectItem row);

    void RemoveDefectItem(ProcessDefectItem row);

    void ExpectVersion(Process process, long version);

    /// <summary>保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>，编号重复抛 <see cref="ProcessCodeDuplicatedException"/>，引用的用户 / 不良品项被并发删除抛 <see cref="ProcessRelationViolatedException"/>。</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record ProcessUserRef(Guid Id, string Name, bool IsEnabled);

/// <summary>并发新增了同一编号，被唯一索引 <c>ux_process_tenant_id_code</c> 拦下。</summary>
public sealed class ProcessCodeDuplicatedException(Exception innerException)
    : Exception("工序编号重复。", innerException);

/// <summary>违反子表对用户或不良品项的外键（校验之后被并发删除）。</summary>
public sealed class ProcessRelationViolatedException(Exception innerException)
    : Exception("工序引用的用户或不良品项不存在。", innerException);

/// <summary>
/// 工序被后续业务引用的判定（F-B04：被工艺路线引用后不可删除，只能停用）。工艺路线（BE-210）上线前默认没有引用；
/// 接入时替换默认实现。在工序用例的事务内调用。
/// </summary>
public interface IProcessReferences
{
    Task<bool> IsReferencedAsync(Guid processId, CancellationToken cancellationToken);
}
