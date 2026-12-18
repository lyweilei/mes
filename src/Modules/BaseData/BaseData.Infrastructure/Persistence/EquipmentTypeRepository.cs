using BaseData.Application.EquipmentTypes;
using BaseData.Contracts.EquipmentTypes;
using BaseData.Domain.EquipmentTypes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.Lists;

namespace BaseData.Infrastructure.Persistence;

internal sealed class EquipmentTypeRepository(BaseDataDbContext db) : IEquipmentTypeRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<EquipmentType?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.EquipmentTypes.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.EquipmentTypes.AnyAsync(item => item.Code == code, cancellationToken);

    public async Task<(IReadOnlyList<EquipmentType> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.EquipmentTypes.AsNoTracking().Where(item => item.Status == EquipmentTypeStatuses.Active);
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

    public void Add(EquipmentType item) => db.EquipmentTypes.Add(item);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(EquipmentType item) => db.EquipmentTypes.Remove(item);

    public void ExpectVersion(EquipmentType item, long version) => db.ExpectVersion(item, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.EquipmentTypeCodeIndex,
        })
        {
            throw new EquipmentTypeCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            throw new EquipmentTypeReferencedException(exception);
        }
    }
}

/// <summary>设备类型的显示名（引用字段的 <c>display</c>，如设备的类型）：「编号 名称」，已停用的也照常返回。</summary>
internal sealed class EquipmentTypeDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => EquipmentTypeObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.EquipmentTypes.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.Code + " " + item.Name, token).ConfigureAwait(false),
            cancellationToken);
}
