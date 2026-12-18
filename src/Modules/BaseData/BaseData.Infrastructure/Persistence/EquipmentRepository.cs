using BaseData.Application.Equipments;
using BaseData.Application.EquipmentTypes;
using BaseData.Domain.Equipments;
using BaseData.Domain.EquipmentTypes;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class EquipmentRepository(BaseDataDbContext db) : IEquipmentRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Equipment?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Equipments.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Equipments.AnyAsync(item => item.Code == code, cancellationToken);

    public Task<EquipmentType?> FindTypeAsync(Guid id, CancellationToken cancellationToken) =>
        db.EquipmentTypes.AsNoTracking().SingleOrDefaultAsync(type => type.Id == id, cancellationToken);

    public void Add(Equipment item) => db.Equipments.Add(item);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Equipment item) => db.Equipments.Remove(item);

    public void ExpectVersion(Equipment item, long version) => db.ExpectVersion(item, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.EquipmentCodeIndex,
        })
        {
            throw new EquipmentCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.EquipmentTypeForeignKey,
        })
        {
            throw new EquipmentTypeMissingException(exception);
        }
    }
}

/// <summary>设备类型被设备选用后不可删除，只能停用（F-B08）。</summary>
internal sealed class EquipmentTypeReferences(BaseDataDbContext db) : IEquipmentTypeReferences
{
    public Task<bool> IsReferencedAsync(Guid equipmentTypeId, CancellationToken cancellationToken) =>
        db.Equipments.AnyAsync(item => item.TypeId == equipmentTypeId, cancellationToken);
}
