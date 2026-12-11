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

    public async Task<(IReadOnlyList<Unit> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Units.AsNoTracking().Where(unit => unit.IsEnabled);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(unit => EF.Functions.ILike(unit.Code, pattern, LikePattern.Escape) || EF.Functions.ILike(unit.Name, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(unit => unit.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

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
