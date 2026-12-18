using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sample.Application.Vouchers;
using Sample.Domain.Vouchers;

namespace Sample.Infrastructure.Persistence;

internal sealed class VoucherRepository(SampleDbContext db) : IVoucherRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, commitWhen, cancellationToken);

    public Task<Voucher?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Vouchers.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Vouchers.AnyAsync(item => item.Code == code, cancellationToken);

    public void Add(Voucher item) => db.Vouchers.Add(item);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Voucher item) => db.Vouchers.Remove(item);

    public void ExpectVersion(Voucher item, long version) => db.ExpectVersion(item, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SampleDbContext.VoucherCodeIndex,
        })
        {
            throw new VoucherCodeDuplicatedException(exception);
        }
    }
}
