using BaseData.Application.DefectItems;
using BaseData.Application.Processes;
using BaseData.Contracts.Users;
using BaseData.Domain.DefectItems;
using BaseData.Domain.Processes;
using BaseData.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel.Lists;

namespace BaseData.Infrastructure.Persistence;

internal sealed class ProcessRepository(BaseDataDbContext db) : IProcessRepository
{
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(action, cancellationToken);

    public Task<Process?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Processes
            .Include(process => process.ReportUsers)
            .Include(process => process.DefectItems)
            .AsSplitQuery()
            .SingleOrDefaultAsync(process => process.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Processes.AnyAsync(process => process.Code == code, cancellationToken);

    public async Task<(IReadOnlyList<Process> Items, long Total)> LookupAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Processes.AsNoTracking().Where(process => process.Status == ProcessStatuses.Active);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(process =>
                EF.Functions.ILike(process.Code, pattern, LikePattern.Escape)
                || EF.Functions.ILike(process.Name, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(process => process.Code).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public async Task<(IReadOnlyList<ProcessUserRef> Items, long Total)> LookupUsersAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking().Where(user => user.Status == UserStatuses.Active);
        if (LikePattern.For(keyword) is { } pattern)
        {
            query = query.Where(user =>
                EF.Functions.ILike(user.Name, pattern, LikePattern.Escape)
                || EF.Functions.ILike(user.Account, pattern, LikePattern.Escape));
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(user => user.Account).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(user => new ProcessUserRef(user.Id, user.Name, user.Status == UserStatuses.Active)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    public async Task<IReadOnlyDictionary<Guid, ProcessUserRef>> FindUsersAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().Where(user => ids.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => new ProcessUserRef(user.Id, user.Name, user.Status == UserStatuses.Active), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, DefectItem>> FindDefectItemsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.DefectItems.AsNoTracking().Where(item => ids.Contains(item.Id)).ToDictionaryAsync(item => item.Id, cancellationToken).ConfigureAwait(false);

    public void Add(Process process) => db.Processes.Add(process);

    public void DiscardPending() => db.ChangeTracker.Clear();

    public void Remove(Process process) => db.Processes.Remove(process);

    public void AddReportUser(ProcessReportUser row) => db.ProcessReportUsers.Add(row);

    public void RemoveReportUser(ProcessReportUser row) => db.ProcessReportUsers.Remove(row);

    public void AddDefectItem(ProcessDefectItem row) => db.ProcessDefectItems.Add(row);

    public void RemoveDefectItem(ProcessDefectItem row) => db.ProcessDefectItems.Remove(row);

    public void ExpectVersion(Process process, long version) => db.ExpectVersion(process, version);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BaseDataDbContext.ProcessCodeIndex,
        })
        {
            throw new ProcessCodeDuplicatedException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: BaseDataDbContext.ProcessReportUserUserForeignKey or BaseDataDbContext.ProcessDefectItemItemForeignKey,
        })
        {
            throw new ProcessRelationViolatedException(exception);
        }
    }
}

/// <summary>工序被工艺路线的工序行引用后不可删除，只能停用（F-B04）。报工引用（Phase 2）接入时再叠加。</summary>
internal sealed class ProcessReferences(BaseDataDbContext db) : IProcessReferences
{
    public Task<bool> IsReferencedAsync(Guid processId, CancellationToken cancellationToken) =>
        db.RoutingSteps.AnyAsync(step => step.ProcessId == processId, cancellationToken);
}

/// <summary>不良品项被工序选择后不可删除，只能停用（F-B11）。报工引用（Phase 2）接入时再叠加。</summary>
internal sealed class DefectItemReferences(BaseDataDbContext db) : IDefectItemReferences
{
    public Task<bool> IsReferencedAsync(Guid defectItemId, CancellationToken cancellationToken) =>
        db.ProcessDefectItems.AnyAsync(row => row.DefectItemId == defectItemId, cancellationToken);
}

/// <summary>工序的显示名（引用字段的 <c>display</c>，如工艺路线行的工序）：「编号 名称」，已停用的也照常返回。</summary>
internal sealed class ProcessDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => BaseData.Contracts.Processes.ProcessObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Processes.AsNoTracking()
                .Where(process => ids.Contains(process.Id))
                .ToDictionaryAsync(process => process.Id, process => process.Code + " " + process.Name, token).ConfigureAwait(false),
            cancellationToken);
}

/// <summary>用户的显示名（引用字段的 <c>display</c>）：姓名，已停用的用户也照常返回。</summary>
internal sealed class UserDisplayResolver(BaseDataDbContext db) : IReferenceDisplayResolver
{
    public string ObjectCode => UserObject.Code;

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyDictionary<Guid, string>>(
            async token => await db.Users.AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.Name, token).ConfigureAwait(false),
            cancellationToken);
}
