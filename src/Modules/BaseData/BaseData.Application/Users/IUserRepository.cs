using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Concurrency;

namespace BaseData.Application.Users;

/// <summary>用户聚合的持久化（实现在 Infrastructure，EF Core）。读写都要包在 <see cref="ExecuteInTransactionAsync{T}"/> 里。</summary>
public interface IUserRepository
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);

    /// <summary>按 ID 取用户（含所属部门），被跟踪。</summary>
    Task<AppUser?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> AccountExistsAsync(string account, CancellationToken cancellationToken);

    /// <summary>本租户已启用的用户数（占用名额的用户）。</summary>
    Task<int> CountEnabledAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 取得本租户用户名额的事务级排他锁（<c>pg_advisory_xact_lock</c>，事务结束自动释放）。新增或启用用户前先加锁再计数，
    /// 避免两个并发请求都看到「还有一个名额」而同时通过。
    /// </summary>
    Task LockQuotaAsync(CancellationToken cancellationToken);

    /// <summary>本租户租户管理员的用户 ID；还没有则为 <see langword="null"/>。</summary>
    Task<Guid?> FindTenantAdminIdAsync(CancellationToken cancellationToken);

    /// <summary>按条件分页查询（只读），按账号排序；只返回 <paramref name="scope"/> 数据范围内的用户（<paramref name="currentUserId"/> 为当前用户，供「本人」范围）。</summary>
    Task<(IReadOnlyList<AppUser> Items, int Total)> QueryAsync(UserListQuery query, Platform.Kernel.Permissions.DataScope scope, Guid? currentUserId, CancellationToken cancellationToken);

    /// <summary>按 ID 取部门的启用状态与名称（只含存在的）。</summary>
    Task<IReadOnlyList<DepartmentRef>> FindDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>候选查询：只含启用的用户，keyword 匹配姓名 / 账号，按账号排序；不做数据范围过滤。</summary>
    Task<(IReadOnlyList<UserLookupRef> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>按 ID 取用户姓名：不限启用状态，不做数据范围过滤；只含本租户存在的。</summary>
    Task<IReadOnlyList<UserNameRef>> FindNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(AppUser user);

    /// <summary>以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）。</summary>
    void ExpectVersion(AppUser user, long version);

    /// <summary>
    /// 保存。并发冲突抛 <see cref="ConcurrencyConflictException"/>；账号重复（唯一索引）抛 <see cref="UserAccountDuplicatedException"/>；
    /// 所属部门外键冲突（校验后被并发删除）抛 <see cref="UserRelationViolatedException"/>。
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record DepartmentRef(Guid Id, string Name, bool IsEnabled);

/// <summary>用户 ID 与姓名。</summary>
public sealed record UserNameRef(Guid Id, string Name);

/// <summary>用户候选项的最小字段（不含手机号等）。</summary>
public sealed record UserLookupRef(Guid Id, string Account, string Name);

/// <summary>并发新增了同一账号，被唯一索引 <c>ux_app_user_tenant_id_account</c> 拦下。</summary>
public sealed class UserAccountDuplicatedException(Exception innerException)
    : Exception("用户账号重复。", innerException);

/// <summary>并发创建了第二个租户管理员，被部分唯一索引 <c>ux_app_user_tenant_id_admin</c> 拦下。</summary>
public sealed class TenantAdminDuplicatedException(Exception innerException)
    : Exception("租户管理员已存在。", innerException);

/// <summary>违反所属部门外键。</summary>
public sealed class UserRelationViolatedException(Exception innerException)
    : Exception("用户与部门的关联冲突。", innerException);
