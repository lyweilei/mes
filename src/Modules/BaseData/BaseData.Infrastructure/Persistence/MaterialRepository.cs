using BaseData.Application.MaterialCategories;
using BaseData.Application.Materials;
using BaseData.Application.Units;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Routings;
using BaseData.Domain.Units;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class MaterialRepository(BaseDataDbContext db) : IMaterialRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, commitWhen, cancellationToken);

    public Task<Material?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Materials.SingleOrDefaultAsync(material => material.Id == id, cancellationToken);

    public Task<MaterialCategory?> FindCategoryAsync(Guid id, CancellationToken cancellationToken) =>
        db.MaterialCategories.AsNoTracking().SingleOrDefaultAsync(category => category.Id == id, cancellationToken);

    public Task<Unit?> FindUnitAsync(Guid id, CancellationToken cancellationToken) =>
        db.Units.AsNoTracking().SingleOrDefaultAsync(unit => unit.Id == id, cancellationToken);

    public Task<Routing?> FindRoutingAsync(Guid id, CancellationToken cancellationToken) =>
        db.Routings.AsNoTracking().SingleOrDefaultAsync(routing => routing.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Materials.AnyAsync(material => material.Code == code, cancellationToken);

    public async Task<(IReadOnlyList<Material> Items, long Total)> LookupAsync(string? keyword, string? materialType, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Materials.AsNoTracking().Where(material => material.Status == MaterialStatuses.Active);
        if (!string.IsNullOrWhiteSpace(materialType))
        {
            query = query.Where(material => material.MaterialType == materialType);
        }

        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(material =>
                EF.Functions.ILike(material.Code, pattern, LikePattern.Escape)
                || EF.Functions.ILike(material.Name, pattern, LikePattern.Escape)
                || (material.Spec != null && EF.Functions.ILike(material.Spec, pattern, LikePattern.Escape)));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(material => material.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public async Task<IReadOnlyDictionary<Guid, Unit>> FindUnitsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Units.AsNoTracking().Where(unit => ids.Contains(unit.Id)).ToDictionaryAsync(unit => unit.Id, cancellationToken).ConfigureAwait(false);

    public void Add(Material material) => db.Materials.Add(material);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Material material) => db.Materials.Remove(material);

    public void ExpectVersion(Material material, long version) => db.ExpectVersion(material, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.MaterialCodeIndex,
        })
        {
            throw new MaterialCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.MaterialCategoryForeignKey or BaseDataDbContext.MaterialUnitForeignKey or BaseDataDbContext.MaterialDefaultRoutingForeignKey,
        })
        {
            throw new MaterialRelationViolatedException(exception);
        }
    }
}

/// <summary>物料引用物料分类：有物料属于该分类时不可删除。</summary>
internal sealed class MaterialCategoryUsage(BaseDataDbContext db) : IMaterialCategoryUsage
{
    public Task<bool> HasMaterialsAsync(Guid categoryId, CancellationToken cancellationToken) =>
        db.Materials.AnyAsync(material => material.CategoryId == categoryId, cancellationToken);
}

/// <summary>物料引用计量单位：被物料使用的单位不可删除。</summary>
internal sealed class UnitUsage(BaseDataDbContext db) : IUnitUsage
{
    public Task<bool> IsUsedAsync(Guid unitId, CancellationToken cancellationToken) =>
        db.Materials.AnyAsync(material => material.UomId == unitId, cancellationToken);
}
