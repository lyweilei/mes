using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using Platform.Kernel.Records;

namespace BaseData.Application.Users;

/// <summary>用户聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <c>ExecuteInTransactionAsync</c> 里。</summary>
public interface IUserRepository : IRecordStore<AppUser>
{
    /// <summary><paramref name="commitWhen"/> 对结果为假（如失败的 <c>Result</c>）时回滚整个事务（整批导入用）。</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken);

    /// <summary>本租户已启用的用户数（占用名额的用户）。</summary>
    Task<int> CountEnabledAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 取得本租户用户名额的事务级排他锁（<c>pg_advisory_xact_lock</c>，事务结束自动释放）。新增或启用用户前先加锁再计数，
    /// 避免两个并发请求都看到「还有一个名额」而同时通过。
    /// </summary>
    Task LockQuotaAsync(CancellationToken cancellationToken);

    /// <summary>本租户租户管理员的用户 ID；还没有则为 <see langword="null"/>。</summary>
    Task<Guid?> FindTenantAdminIdAsync(CancellationToken cancellationToken);

    /// <summary>按 ID 取部门的启用状态与名称（只含存在的）。</summary>
    Task<IReadOnlyList<DepartmentRef>> FindDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// 对这些部门加共享行锁（<c>FOR SHARE</c>，事务结束释放）并返回仍存在的个数。保存用户前调用：与删除部门的排他锁互斥，
    /// 保证「部门被删除」与「用户被分配到该部门」不会同时成功（原外键约束的替代，见迁移 20261218000000）。
    /// </summary>
    Task<int> LockDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>候选查询：只含启用的用户，keyword 匹配姓名 / 账号，按账号排序；不做数据范围过滤。</summary>
    Task<(IReadOnlyList<UserLookupRef> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>按 ID 取用户姓名：不限启用状态，不做数据范围过滤；只含本租户存在的。</summary>
    Task<IReadOnlyList<UserNameRef>> FindNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>所属部门与给定部门有交集的用户 ID（数据范围）。</summary>
    Task<IReadOnlySet<Guid>> FindUserIdsInDepartmentsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken cancellationToken);
}

public sealed record DepartmentRef(Guid Id, string Name, bool IsEnabled);

/// <summary>用户 ID 与姓名。</summary>
public sealed record UserNameRef(Guid Id, string Name);

/// <summary>用户候选项的最小字段（不含手机号等）。</summary>
public sealed record UserLookupRef(Guid Id, string Account, string Name);

/// <summary>并发新增了同一账号，被唯一索引 <c>ux_app_user_tenant_id_account</c> 拦下。</summary>
public sealed class UserAccountDuplicatedException(Exception innerException)
    : RecordCodeDuplicatedException("用户账号重复。", innerException);

/// <summary>并发创建了第二个租户管理员，被部分唯一索引 <c>ux_app_user_tenant_id_admin</c> 拦下。</summary>
public sealed class TenantAdminDuplicatedException(Exception innerException)
    : Exception("租户管理员已存在。", innerException);
