using BaseData.Application.Users;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Infrastructure.Persistence;

internal sealed class UserRepository(BaseDataDbContext db, ITenantContext tenantContext) : IUserRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<AppUser?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.Include(user => user.Departments).SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<bool> AccountExistsAsync(string account, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(user => user.Account == account, cancellationToken);

    public Task<int> CountEnabledAsync(CancellationToken cancellationToken) =>
        db.Users.CountAsync(user => user.IsEnabled, cancellationToken);

    public async Task LockQuotaAsync(CancellationToken cancellationToken)
    {
        var key = $"basedata.user_quota:{tenantContext.TenantId}";
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken).ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<UserLookupRef> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking().Where(user => user.IsEnabled);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(user =>
                EF.Functions.ILike(user.Name, pattern, LikePattern.Escape)
                || EF.Functions.ILike(user.Account, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(user => user.Account).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(user => new UserLookupRef(user.Id, user.Account, user.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public async Task<IReadOnlyList<UserNameRef>> FindNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().Where(user => ids.Contains(user.Id))
            .Select(user => new UserNameRef(user.Id, user.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Guid?> FindTenantAdminIdAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().Where(user => user.IsTenantAdmin).Select(user => (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<(IReadOnlyList<AppUser> Items, int Total)> QueryAsync(UserListQuery query, Platform.Kernel.Permissions.DataScope scope, Guid? currentUserId, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking();
        if (!scope.All)
        {
            // 数据范围：范围含「本人」则含自己；其余按所属部门（ID 集合参数化传入，不拼接 SQL）
            var departmentIds = scope.DepartmentIds.ToList();
            var includeSelf = scope.Self;
            users = users.Where(user =>
                (includeSelf && user.Id == currentUserId)
                || user.Departments.Any(item => departmentIds.Contains(item.DepartmentId)));
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var pattern = $"%{EscapeLike(query.Keyword.Trim())}%";
            users = users.Where(user =>
                EF.Functions.ILike(user.Account, pattern, "\\")
                || EF.Functions.ILike(user.Name, pattern, "\\")
                || EF.Functions.ILike(user.Phone, pattern, "\\"));
        }

        if (query.DepartmentId is { } departmentId)
        {
            users = users.Where(user => user.Departments.Any(item => item.DepartmentId == departmentId));
        }

        if (query.IsEnabled is { } isEnabled)
        {
            users = users.Where(user => user.IsEnabled == isEnabled);
        }

        var total = await users.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await users
            .Include(user => user.Departments)
            .OrderBy(user => user.Account)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return (items, total);
    }

    public async Task<IReadOnlyList<DepartmentRef>> FindDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Departments.AsNoTracking()
            .Where(department => ids.Contains(department.Id))
            .Select(department => new DepartmentRef(department.Id, department.Name, department.Status == Domain.Departments.DepartmentStatuses.Active))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public void Add(AppUser user) => db.Users.Add(user);

    public void ExpectVersion(AppUser user, long version) => db.ExpectVersion(user, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // 关联行的键由代码赋值（非库生成），经导航加入已跟踪用户时 EF 会判为 Modified：库里没有这行，必须当作新增
        db.ChangeTracker.DetectChanges();
        foreach (var entry in db.ChangeTracker.Entries<AppUserDepartment>().Where(entry => entry.State == EntityState.Modified))
        {
            entry.State = EntityState.Added;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.UserAccountIndex,
        })
        {
            throw new UserAccountDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.TenantAdminIndex,
        })
        {
            throw new TenantAdminDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.UserDepartmentForeignKey,
        })
        {
            throw new UserRelationViolatedException(exception);
        }
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
