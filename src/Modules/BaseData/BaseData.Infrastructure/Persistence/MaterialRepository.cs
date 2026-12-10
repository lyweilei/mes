using BaseData.Application.Materials;
using BaseData.Domain.Materials;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class MaterialRepository(BaseDataDbContext db) : IMaterialRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Material?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Materials.SingleOrDefaultAsync(material => material.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Materials.AnyAsync(material => material.Code == code, cancellationToken);

    public void Add(Material material) => db.Materials.Add(material);

    public void Remove(Material material) => db.Materials.Remove(material);

    public void ExpectVersion(Material material, uint version) =>
        db.Entry(material).Property(item => item.Version).OriginalValue = version;

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new MaterialConcurrencyException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.MaterialCodeIndex,
        })
        {
            throw new MaterialCodeDuplicatedException(exception);
        }
    }
}
