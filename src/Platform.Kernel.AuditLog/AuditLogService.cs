using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Auditing;
using Platform.Kernel.AuditLog.Domain;
using Platform.Kernel.AuditLog.Persistence;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.AuditLog;

/// <summary>
/// 操作日志的独立写入（<see cref="IAuditLog"/>）与查询（F-K10）。实体变更不走这里，由数据层拦截器与业务同事务写入。
/// 日志只增不改，所以没有任何修改或删除用例。
/// </summary>
internal sealed class AuditLogService(
    AuditLogDbContext db,
    ITenantContext tenantContext,
    IServiceScopeFactory scopeFactory) : IAuditLog
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;

    public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return db.ExecuteInTransactionAsync(token => db.WriteAuditAsync(entry, token), cancellationToken);
    }

    public async Task WriteForAsync(Guid tenantId, Guid? userId, AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // 租户上下文一个作用域只能服务一个租户：登录链路等没有租户上下文的调用方用独立作用域
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, userId);
        var scoped = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>();
        await scoped.ExecuteInTransactionAsync(token => scoped.WriteAuditAsync(entry, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>单据详情「变更记录」：某条记录的全部日志，时间倒序。</summary>
    public async Task<Result<AuditLogPage>> RecordHistoryAsync(string objectCode, Guid recordId, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        return await QueryAsync(
            query => query.Where(item => item.ObjectCode == objectCode && item.RecordId == recordId), page, pageSize, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>系统设置下的全局日志查询。</summary>
    public async Task<Result<AuditLogPage>> SearchAsync(AuditLogFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var errors = new List<FieldError>();
        if (filter.Category is { } category && !AuditCategories.All.Contains(category))
        {
            errors.Add(FieldError.Validation("category", "validation.option_invalid"));
        }

        if (filter.From is { } from && filter.To is { } to && from >= to)
        {
            errors.Add(FieldError.Validation("to", "validation.min"));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var keyword = string.IsNullOrWhiteSpace(filter.Keyword) ? null : $"%{Escape(filter.Keyword.Trim())}%";
        return await QueryAsync(
            query =>
            {
                if (filter.Category is { } c)
                {
                    query = query.Where(item => item.Category == c);
                }

                if (filter.Action is { Length: > 0 } action)
                {
                    query = query.Where(item => item.Action == action);
                }

                if (filter.ObjectCode is { Length: > 0 } objectCode)
                {
                    query = query.Where(item => item.ObjectCode == objectCode);
                }

                if (filter.UserId is { } userId)
                {
                    query = query.Where(item => item.UserId == userId);
                }

                if (filter.From is { } start)
                {
                    query = query.Where(item => item.OccurredAt >= start);
                }

                if (filter.To is { } end)
                {
                    query = query.Where(item => item.OccurredAt < end);
                }

                if (keyword is not null)
                {
                    query = query.Where(item => EF.Functions.ILike(item.RecordLabel!, keyword, "\\") || EF.Functions.ILike(item.Detail!, keyword, "\\"));
                }

                return query;
            },
            filter.Page,
            filter.PageSize,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<AuditLogPage>> QueryAsync(
        Func<IQueryable<AuditLogEntry>, IQueryable<AuditLogEntry>> where, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var currentPage = Math.Max(page ?? 1, 1);
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);

        return await db.ExecuteInTransactionAsync<Result<AuditLogPage>>(
            async token =>
            {
                var query = where(db.Entries.AsNoTracking());
                var total = await query.LongCountAsync(token).ConfigureAwait(false);
                var rows = await query
                    .OrderByDescending(item => item.OccurredAt).ThenByDescending(item => item.Id)
                    .Skip((currentPage - 1) * size).Take(size)
                    .ToListAsync(token).ConfigureAwait(false);
                return new AuditLogPage { Items = [.. rows.Select(ToDto)], Total = total, Page = currentPage, PageSize = size };
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static AuditLogDto ToDto(AuditLogEntry entry) => new()
    {
        Id = entry.Id,
        OccurredAt = entry.OccurredAt,
        UserId = entry.UserId,
        Category = entry.Category,
        Action = entry.Action,
        ObjectCode = entry.ObjectCode,
        RecordId = entry.RecordId,
        RecordLabel = entry.RecordLabel,
        Changes = JsonSerializer.Deserialize<List<FieldChange>>(entry.Changes, AuditJson.Options) ?? [],
        Detail = entry.Detail,
    };

    private static string Escape(string keyword) =>
        keyword.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
