using BaseData.Application.MaterialCategories;
using BaseData.Application.Materials;
using BaseData.Application.Units;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class MaterialRepository(BaseDataDbContext db) : IMaterialRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Material?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Materials.SingleOrDefaultAsync(material => material.Id == id, cancellationToken);

    public Task<MaterialCategory?> FindCategoryAsync(Guid id, CancellationToken cancellationToken) =>
        db.MaterialCategories.AsNoTracking().SingleOrDefaultAsync(category => category.Id == id, cancellationToken);

    public Task<Unit?> FindUnitAsync(Guid id, CancellationToken cancellationToken) =>
        db.Units.AsNoTracking().SingleOrDefaultAsync(unit => unit.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Materials.AnyAsync(material => material.Code == code, cancellationToken);

    public void Add(Material material) => db.Materials.Add(material);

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
            ConstraintName: BaseDataDbContext.MaterialCategoryForeignKey or BaseDataDbContext.MaterialUnitForeignKey,
        })
        {
            throw new MaterialRelationViolatedException(exception);
        }
    }
}

/// <summary>BOM / 工艺路线（M2）尚未实现，没有任何东西引用物料。</summary>
internal sealed class NoMaterialReferences : IMaterialReferences
{
    public Task<bool> IsReferencedAsync(Guid materialId, CancellationToken cancellationToken) => Task.FromResult(false);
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
