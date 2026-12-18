using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;

namespace Platform.Identity.Operators;

/// <summary>平台操作日志的一行（读取）。</summary>
/// <param name="Id">日志 ID。</param>
/// <param name="OccurredAt">发生时间。</param>
/// <param name="OperatorId">操作人（运营账号 ID）；系统动作为空。</param>
/// <param name="OperatorName">操作人姓名（取自运营账号；系统动作为空）。</param>
/// <param name="Action">动作代码。</param>
/// <param name="TargetType">操作对象类型。</param>
/// <param name="TargetId">操作对象标识。</param>
/// <param name="Detail">补充说明。</param>
/// <param name="ClientIp">客户端地址。</param>
public sealed record OperatorAuditLogDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid? OperatorId,
    string? OperatorName,
    string Action,
    string? TargetType,
    string? TargetId,
    string? Detail,
    string? ClientIp);

/// <summary>分页结果。</summary>
/// <typeparam name="T">行类型。</typeparam>
/// <param name="Items">当前页。</param>
/// <param name="Total">总数。</param>
/// <param name="Page">页码（从 1 开始）。</param>
/// <param name="PageSize">每页条数。</param>
public sealed record OperatorPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize);

/// <summary>
/// 平台操作日志的写入与查询（PRD F-A08）。表只追加，这里不提供修改与删除。
/// </summary>
[PlatformOperation]
internal sealed class OperatorAuditLogger(SystemDbContext db, IHttpContextAccessor httpContextAccessor, TimeProvider timeProvider) : IOperatorAuditLog
{
    private const int MaxTextLength = 500;

    public async Task WriteAsync(Guid? operatorId, OperatorAuditEntry entry, CancellationToken cancellationToken)
    {
        Stage(operatorId, entry);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>只登记、不保存：与账号变更放进同一次保存，操作与留痕同成败。</summary>
    internal void Stage(Guid? operatorId, OperatorAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        db.Add(new OperatorAuditRecord
        {
            Id = Guid.CreateVersion7(),
            OperatorId = operatorId,
            Action = entry.Action,
            TargetType = entry.TargetType,
            TargetId = entry.TargetId,
            Detail = entry.Detail is { Length: > MaxTextLength } detail ? detail[..MaxTextLength] : entry.Detail,
            ClientIp = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            OccurredAt = timeProvider.GetUtcNow(),
        });
    }

    public async Task<OperatorPage<OperatorAuditLogDto>> ListAsync(Guid? operatorId, string? action, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(pageSize ?? OperatorAccountStore.DefaultPageSize, 1, OperatorAccountStore.MaxPageSize);
        var current = Math.Max(page ?? 1, 1);

        var query = db.Set<OperatorAuditRecord>().AsNoTracking();
        if (operatorId is { } id)
        {
            query = query.Where(record => record.OperatorId == id);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var actionFilter = action.Trim();
            query = query.Where(record => record.Action == actionFilter);
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query
            .OrderByDescending(record => record.OccurredAt).ThenByDescending(record => record.Id)
            .Skip((current - 1) * size).Take(size)
            .GroupJoin(
                db.Set<OperatorAccount>().AsNoTracking(),
                record => record.OperatorId,
                account => account.Id,
                (record, accounts) => new { record, accounts })
            .SelectMany(
                joined => joined.accounts.DefaultIfEmpty(),
                (joined, account) => new OperatorAuditLogDto(
                    joined.record.Id,
                    joined.record.OccurredAt,
                    joined.record.OperatorId,
                    account == null ? null : account.Name,
                    joined.record.Action,
                    joined.record.TargetType,
                    joined.record.TargetId,
                    joined.record.Detail,
                    joined.record.ClientIp))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new OperatorPage<OperatorAuditLogDto>(items, total, current, size);
    }
}
