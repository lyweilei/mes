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

/// <summary>物料表尚无分类字段（BE-115 加上），在此之前没有物料引用分类。</summary>
internal sealed class NoMaterialCategoryUsage : IMaterialCategoryUsage
{
    public Task<bool> HasMaterialsAsync(Guid categoryId, CancellationToken cancellationToken) => Task.FromResult(false);
}
