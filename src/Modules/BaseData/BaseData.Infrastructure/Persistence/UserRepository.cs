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

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, commitWhen, cancellationToken);

    public Task<AppUser?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string account, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(user => user.Account == account, cancellationToken);

    public Task<int> CountEnabledAsync(CancellationToken cancellationToken) =>
        db.Users.CountAsync(user => user.Status == UserStatuses.Active, cancellationToken);

    public async Task LockQuotaAsync(CancellationToken cancellationToken)
    {
        var key = $"basedata.user_quota:{tenantContext.TenantId}";
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken).ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<UserLookupRef> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking().Where(user => user.Status == UserStatuses.Active);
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

    public async Task<IReadOnlySet<Guid>> FindUserIdsInDepartmentsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken cancellationToken)
    {
        var ids = departmentIds.ToArray();
        return (await db.Users.AsNoTracking()
            .Where(user => user.DepartmentIds.Any(id => ids.Contains(id)))
            .Select(user => user.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
    }

    public async Task<IReadOnlyList<DepartmentRef>> FindDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Departments.AsNoTracking()
            .Where(department => ids.Contains(department.Id))
            .Select(department => new DepartmentRef(department.Id, department.Name, department.Status == Domain.Departments.DepartmentStatuses.Active))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<int> LockDepartmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var array = ids.ToArray();
        return (await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM basedata.department WHERE id = ANY({array}) ORDER BY id FOR SHARE").ToListAsync(cancellationToken).ConfigureAwait(false)).Count;
    }

    public void Add(AppUser user) => db.Users.Add(user);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(AppUser user) => db.Users.Remove(user);

    public void ExpectVersion(AppUser user, long version) => db.ExpectVersion(user, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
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
    }
}
