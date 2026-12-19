using BaseData.Application.Routings;
using BaseData.Domain.Materials;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BaseData.Infrastructure.Persistence;

internal sealed class RoutingRepository(BaseDataDbContext db) : IRoutingRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, commitWhen, cancellationToken);

    public Task<Routing?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Routings.Include(routing => routing.Materials).Include(routing => routing.Steps).AsSplitQuery().SingleOrDefaultAsync(routing => routing.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Routing>> FindByLineageAsync(Guid lineageId, CancellationToken cancellationToken) =>
        await db.Routings.AsNoTracking().Include(routing => routing.Materials).Include(routing => routing.Steps).AsSplitQuery()
            .Where(routing => routing.LineageId == lineageId)
            .OrderByDescending(routing => routing.CreatedAt).ThenByDescending(routing => routing.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Routings.AnyAsync(routing => routing.Code == code, cancellationToken);

    public Task<bool> VersionExistsAsync(Guid lineageId, string versionNo, Guid? exceptRoutingId, CancellationToken cancellationToken) =>
        db.Routings.AnyAsync(routing => routing.LineageId == lineageId && routing.VersionNo == versionNo && routing.Id != exceptRoutingId, cancellationToken);

    public async Task<IReadOnlyList<string>> GetVersionNosAsync(Guid lineageId, CancellationToken cancellationToken) =>
        await db.Routings.AsNoTracking().Where(routing => routing.LineageId == lineageId).Select(routing => routing.VersionNo).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Material>> FindMaterialsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Materials.AsNoTracking().Where(material => ids.Contains(material.Id)).ToDictionaryAsync(material => material.Id, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, Process>> FindProcessesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Processes.AsNoTracking().Where(process => ids.Contains(process.Id)).ToDictionaryAsync(process => process.Id, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Routing>> FindActiveByLineageAsync(Guid lineageId, Guid exceptRoutingId, CancellationToken cancellationToken) =>
        await db.Routings
            .Include(routing => routing.Materials)
            .Where(routing => routing.LineageId == lineageId && routing.Status == RoutingStatuses.Active && routing.Id != exceptRoutingId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<RoutingMaterialConflict>> FindMaterialConflictsAsync(IReadOnlyCollection<Guid> materialIds, Guid lineageId, CancellationToken cancellationToken) =>
        await db.RoutingMaterials.AsNoTracking()
            .Where(row => row.IsActive && materialIds.Contains(row.MaterialId))
            .Join(db.Routings.AsNoTracking().Where(routing => routing.LineageId != lineageId), row => row.RoutingId, routing => routing.Id, (row, routing) => new RoutingMaterialConflict(row.MaterialId, routing.Id, routing.Code))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Guid?> FindActiveIdByMaterialAsync(Guid materialId, CancellationToken cancellationToken) =>
        await db.RoutingMaterials.AsNoTracking()
            .Where(row => row.IsActive && row.MaterialId == materialId)
            .Select(row => (Guid?)row.RoutingId)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<(IReadOnlyList<Routing> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Routings.AsNoTracking().Where(routing => routing.Status == RoutingStatuses.Active);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(routing =>
                EF.Functions.ILike(routing.Code, pattern, LikePattern.Escape)
                || EF.Functions.ILike(routing.Name, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(routing => routing.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public void Add(Routing routing) => db.Routings.Add(routing);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Routing routing) => db.Routings.Remove(routing);

    public void AddMaterial(RoutingMaterial row) => db.RoutingMaterials.Add(row);

    public void RemoveMaterial(RoutingMaterial row) => db.RoutingMaterials.Remove(row);

    public void AddStep(RoutingStep row) => db.RoutingSteps.Add(row);

    public void RemoveStep(RoutingStep row) => db.RoutingSteps.Remove(row);

    public void ExpectVersion(Routing routing, long version) => db.ExpectVersion(routing, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BaseDataDbContext.RoutingCodeIndex })
        {
            throw new RoutingCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: BaseDataDbContext.RoutingVersionIndex })
        {
            throw new RoutingVersionDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.RoutingActiveIndex or BaseDataDbContext.RoutingMaterialActiveIndex,
        })
        {
            throw new RoutingActiveConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.RoutingMaterialMaterialForeignKey or BaseDataDbContext.RoutingStepProcessForeignKey,
        })
        {
            throw new RoutingRelationViolatedException(exception);
        }
    }
}
