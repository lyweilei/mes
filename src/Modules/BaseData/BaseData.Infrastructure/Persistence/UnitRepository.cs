using BaseData.Application.Units;
using BaseData.Domain.Units;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class UnitRepository(BaseDataDbContext db) : IUnitRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Unit?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Units.SingleOrDefaultAsync(unit => unit.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Unit>> ListAsync(CancellationToken cancellationToken) =>
        await db.Units.AsNoTracking().OrderBy(unit => unit.Code).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Units.AnyAsync(unit => unit.Code == code, cancellationToken);

    public void Add(Unit unit) => db.Units.Add(unit);

    public void Remove(Unit unit) => db.Units.Remove(unit);

    public void ExpectVersion(Unit unit, long version) => db.ExpectVersion(unit, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.UnitCodeIndex,
        })
        {
            throw new UnitCodeDuplicatedException(exception);
        }
    }
}

/// <summary>物料目前只存单位文本，没有引用单位（BE-115 改为引用），在此之前没有物料使用单位。</summary>
internal sealed class NoUnitUsage : IUnitUsage
{
    public Task<bool> IsUsedAsync(Guid unitId, CancellationToken cancellationToken) => Task.FromResult(false);
}
