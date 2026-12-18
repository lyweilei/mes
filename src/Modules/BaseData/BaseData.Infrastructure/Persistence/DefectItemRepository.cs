using BaseData.Application.DefectItems;
using BaseData.Contracts.DefectItems;
using BaseData.Domain.DefectItems;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.Lists;

namespace BaseData.Infrastructure.Persistence;

internal sealed class DefectItemRepository(BaseDataDbContext db) : IDefectItemRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<DefectItem?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.DefectItems.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.DefectItems.AnyAsync(item => item.Code == code, cancellationToken);

    public async Task<(IReadOnlyList<DefectItem> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.DefectItems.AsNoTracking().Where(item => item.Status == DefectItemStatuses.Active);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(item =>
                EF.Functions.ILike(item.Code, pattern, LikePattern.Escape)
                || EF.Functions.ILike(item.Name, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(item => item.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public void Add(DefectItem item) => db.DefectItems.Add(item);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(DefectItem item) => db.DefectItems.Remove(item);

    public void ExpectVersion(DefectItem item, long version) => db.ExpectVersion(item, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.DefectItemCodeIndex,
        })
        {
            throw new DefectItemCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            throw new DefectItemReferencedException(exception);
        }
    }
}

/// <summary>不良品项的显示名（引用字段的 <c>display</c>，如工序的不良品项多选）：「编号 名称」，已停用的也照常返回。</summary>
internal sealed class DefectItemDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => DefectItemObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.DefectItems.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.Code + " " + item.Name, token).ConfigureAwait(false),
            cancellationToken);
}
