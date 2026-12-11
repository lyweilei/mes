using BaseData.Domain.Departments;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Departments;

/// <summary>部门聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IDepartmentRepository
{
    /// <summary>在一个事务内执行（RLS 租户变量只在事务内设置，ADR 0005 #6）。异常时回滚。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    Task<Department?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>租户的全部部门，按编码排序。</summary>
    Task<IReadOnlyList<Department>> ListAsync(CancellationToken cancellationToken);

    /// <summary>全部部门的「ID → 上级 ID」，用于循环判定。</summary>
    Task<IReadOnlyDictionary<Guid, Guid?>> GetParentMapAsync(CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken);

    Task<bool> HasChildrenAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// 取得本租户部门树的事务级排他锁（<c>pg_advisory_xact_lock</c>，事务结束自动释放）。改上级前先加锁，
    /// 避免两个并发修改各自通过循环判定、合起来却形成环。
    /// </summary>
    Task LockTreeAsync(CancellationToken cancellationToken);

    void Add(Department department);

    void Remove(Department department);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(Department department, long version);

    /// <summary>
    /// 保存。并发冲突抛内核的 <see cref="ConcurrencyConflictException"/>；编码重复（唯一索引）抛 <see cref="DepartmentCodeDuplicatedException"/>；
    /// 上级外键冲突抛 <see cref="DepartmentRelationViolatedException"/>（新增 / 修改时上级已被并发删除，或删除时仍有下级）。
    /// 都会让事务回滚，由用例在事务之外转换为错误码。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>并发新增了同一编码，被唯一索引 <c>ux_department_tenant_id_code</c> 拦下。</summary>
public sealed class DepartmentCodeDuplicatedException(Exception innerException)
    : Exception("部门编码重复。", innerException);

/// <summary>违反上级部门外键 <c>fk_department_parent_department_id</c>。</summary>
public sealed class DepartmentRelationViolatedException(Exception innerException)
    : Exception("部门的上下级关系冲突。", innerException);
