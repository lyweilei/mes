using BaseData.Application.MaterialCategories;
using BaseData.Domain.MaterialCategories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Infrastructure.Persistence;

internal sealed class MaterialCategoryRepository(BaseDataDbContext db, ITenantContext tenantContext) : IMaterialCategoryRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<MaterialCategory?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.MaterialCategories.SingleOrDefaultAsync(category => category.Id == id, cancellationToken);

    public async Task<IReadOnlyList<MaterialCategory>> ListAsync(CancellationToken cancellationToken) =>
        await db.MaterialCategories.AsNoTracking().OrderBy(category => category.Code).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Guid?>> GetParentMapAsync(CancellationToken cancellationToken) =>
        await db.MaterialCategories.AsNoTracking()
            .Select(category => new { category.Id, category.ParentCategoryId })
            .ToDictionaryAsync(category => category.Id, category => category.ParentCategoryId, cancellationToken)
            .ConfigureAwait(false);

    public async Task<(IReadOnlyList<MaterialCategory> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.MaterialCategories.AsNoTracking();
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(category => EF.Functions.ILike(category.Code, pattern, LikePattern.Escape) || EF.Functions.ILike(category.Name, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(category => category.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.MaterialCategories.AnyAsync(category => category.Code == code, cancellationToken);

    public Task<bool> HasChildrenAsync(Guid id, CancellationToken cancellationToken) =>
        db.MaterialCategories.AnyAsync(category => category.ParentCategoryId == id, cancellationToken);

    public async Task LockTreeAsync(CancellationToken cancellationToken)
    {
        var key = $"basedata.material_category:{tenantContext.TenantId}";
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken).ConfigureAwait(false);
    }

    public void Add(MaterialCategory category) => db.MaterialCategories.Add(category);

    public void Remove(MaterialCategory category) => db.MaterialCategories.Remove(category);

    public void ExpectVersion(MaterialCategory category, long version) => db.ExpectVersion(category, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.MaterialCategoryCodeIndex,
        })
        {
            throw new MaterialCategoryCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.MaterialCategoryParentForeignKey,
        })
        {
            throw new MaterialCategoryRelationViolatedException(exception);
        }
    }
}
