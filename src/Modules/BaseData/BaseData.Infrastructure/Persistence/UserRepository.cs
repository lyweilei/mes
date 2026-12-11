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

    public Task<bool> TenantAdminExistsAsync(CancellationToken cancellationToken) =>
        db.Users.AnyAsync(user => user.IsTenantAdmin, cancellationToken);

    public async Task<(IReadOnlyList<AppUser> Items, int Total)> QueryAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking();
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
            .Select(department => new DepartmentRef(department.Id, department.Name, department.IsEnabled))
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
