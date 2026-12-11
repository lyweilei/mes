using BaseData.Application.Departments;
using BaseData.Domain.Departments;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Infrastructure.Persistence;

internal sealed class DepartmentRepository(BaseDataDbContext db, ITenantContext tenantContext) : IDepartmentRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Department?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Departments.SingleOrDefaultAsync(department => department.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Department>> ListAsync(CancellationToken cancellationToken) =>
        await db.Departments.AsNoTracking().OrderBy(department => department.Code).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Guid?>> GetParentMapAsync(CancellationToken cancellationToken) =>
        await db.Departments.AsNoTracking()
            .Select(department => new { department.Id, department.ParentDepartmentId })
            .ToDictionaryAsync(department => department.Id, department => department.ParentDepartmentId, cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Departments.AnyAsync(department => department.Code == code, cancellationToken);

    public Task<bool> HasChildrenAsync(Guid id, CancellationToken cancellationToken) =>
        db.Departments.AnyAsync(department => department.ParentDepartmentId == id, cancellationToken);

    public async Task LockTreeAsync(CancellationToken cancellationToken)
    {
        var key = $"basedata.department:{tenantContext.TenantId}";
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken).ConfigureAwait(false);
    }

    public void Add(Department department) => db.Departments.Add(department);

    public void Remove(Department department) => db.Departments.Remove(department);

    public void ExpectVersion(Department department, long version) => db.ExpectVersion(department, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.DepartmentCodeIndex,
        })
        {
            throw new DepartmentCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.DepartmentParentForeignKey,
        })
        {
            throw new DepartmentRelationViolatedException(exception);
        }
    }
}
