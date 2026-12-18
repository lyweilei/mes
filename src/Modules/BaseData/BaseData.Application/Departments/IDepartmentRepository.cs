using BaseData.Domain.Departments;
using Platform.Kernel.Records;

namespace BaseData.Application.Departments;

/// <summary>部门聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="IRecordStore{TEntity}.ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/> 里。</summary>
public interface IDepartmentRepository : IRecordStore<Department>
{
    /// <summary>租户的全部部门，按编码排序。</summary>
    Task<IReadOnlyList<Department>> ListAsync(CancellationToken cancellationToken);

    /// <summary>全部部门的「ID → 上级 ID」，用于循环判定。</summary>
    Task<IReadOnlyDictionary<Guid, Guid?>> GetParentMapAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 候选项：只含启用的部门，按编码排序；<paramref name="keyword"/> 匹配编码或名称；
    /// <paramref name="visibleIds"/> 不为空时只取这些 ID（数据范围）。
    /// </summary>
    Task<(IReadOnlyList<Department> Items, long Total)> LookupAsync(string? keyword, IReadOnlySet<Guid>? visibleIds, int page, int pageSize, CancellationToken cancellationToken);

    Task<bool> HasChildrenAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// 取得本租户部门树的事务级排他锁（<c>pg_advisory_xact_lock</c>，事务结束自动释放）。改上级前先加锁，
    /// 避免两个并发修改各自通过循环判定、合起来却形成环。
    /// </summary>
    Task LockTreeAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_department_tenant_id_code</c> 拦下。</summary>
public sealed class DepartmentCodeDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("部门编码重复。", innerException);

/// <summary>新增 / 修改时违反上级部门外键 <c>fk_department_parent_department_id</c>：校验之后上级被并发删除。</summary>
public sealed class DepartmentRelationViolatedException(Exception innerException)
    : Exception("部门的上级不存在。", innerException);

/// <summary>删除时违反上级部门外键：校验之后又有人在它下面新增了部门。</summary>
public sealed class DepartmentChildrenAppearedException(Exception innerException)
    : Exception("部门下已有下级部门。", innerException);
