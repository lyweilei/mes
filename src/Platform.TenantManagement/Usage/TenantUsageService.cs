using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.Usage;

/// <summary>
/// 用量统计（BE-405，PRD F-O03）：按租户按日采集短信条数与附件存储，并给运营后台查询。
/// 跨租户聚合 <c>platform.sms_verification</c> 与 <c>kernel.attachment</c>，只读它们、只写 <c>platform.tenant_usage_daily</c>，因此使用平台级上下文。
/// </summary>
/// <remarks>
/// 自然日按北京时间划分（与到期提醒一致）。采集是幂等的整日重算：同一天重复采集只更新那一行。
/// 短信条数取验证码已发出（<c>code_hash</c> 非空）且记了租户的请求，发送失败的整行回滚、被拒绝的没有验证码，都不计。
/// 附件存储取日末已就绪附件的累计量（以创建时间为准，当日未结束时取采集时刻）；删除了的附件无从回溯，所以已过去日期的存储量以最后一次采集为准。
/// </remarks>
[PlatformOperation]
internal sealed class TenantUsageService(SystemDbContext db, TimeProvider timeProvider)
{
    /// <summary>用量按北京时间自然日统计。</summary>
    public static readonly TimeSpan DisplayOffset = TimeSpan.FromHours(8);

    /// <summary>趋势查询的最大跨度（天）。</summary>
    public const int MaxRangeDays = 366;

    private const int DefaultRangeDays = 30;

    /// <summary>采集昨天（补全日末数据）与今天（当前进度）。</summary>
    public async Task<TenantUsageCollectResult> CollectRecentAsync(CancellationToken cancellationToken)
    {
        var today = TodayOf(timeProvider.GetUtcNow());
        var yesterday = await CollectAsync(today.AddDays(-1), cancellationToken).ConfigureAwait(false);
        var current = await CollectAsync(today, cancellationToken).ConfigureAwait(false);
        return new TenantUsageCollectResult(yesterday.Rows + current.Rows);
    }

    /// <summary>采集某一天：为每个租户（含当日没有任何用量的）写一行，已有则覆盖。</summary>
    public async Task<TenantUsageCollectResult> CollectAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var start = StartOf(date);
        var end = start.AddDays(1);
        // 当日未结束时，存储量只算到现在
        var storageUntil = now < end ? now : end;

        var rows = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO platform.tenant_usage_daily (tenant_id, usage_date, sms_count, storage_bytes, attachment_count, collected_at)
            SELECT t.id, {date}, COALESCE(s.sms_count, 0), COALESCE(a.storage_bytes, 0), COALESCE(a.attachment_count, 0), {now}
            FROM platform.tenant t
            LEFT JOIN (
                SELECT tenant_id, COUNT(*)::int AS sms_count
                FROM platform.sms_verification
                WHERE code_hash IS NOT NULL AND tenant_id IS NOT NULL AND requested_at >= {start} AND requested_at < {end}
                GROUP BY tenant_id) s ON s.tenant_id = t.id
            LEFT JOIN (
                SELECT tenant_id, COALESCE(SUM(size), 0)::bigint AS storage_bytes, COUNT(*)::int AS attachment_count
                FROM kernel.attachment
                WHERE status = 'ready' AND created_at < {storageUntil}
                GROUP BY tenant_id) a ON a.tenant_id = t.id
            ON CONFLICT (tenant_id, usage_date) DO UPDATE
                SET sms_count = EXCLUDED.sms_count,
                    storage_bytes = EXCLUDED.storage_bytes,
                    attachment_count = EXCLUDED.attachment_count,
                    collected_at = EXCLUDED.collected_at
            """,
            cancellationToken).ConfigureAwait(false);
        return new TenantUsageCollectResult(rows);
    }

    /// <summary>某租户在 <paramref name="from"/>~<paramref name="to"/>（含）的用量，缺省最近 30 天。租户不存在返回 404；日期颠倒或跨度超过 366 天返回 400。</summary>
    public async Task<Result<TenantUsageDto>> GetTrendAsync(Guid tenantId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var end = to ?? TodayOf(timeProvider.GetUtcNow());
        var begin = from ?? end.AddDays(1 - DefaultRangeDays);
        if (begin > end)
        {
            return AppError.Validation(FieldError.Validation("from", "validation.date"));
        }

        if (end.DayNumber - begin.DayNumber >= MaxRangeDays)
        {
            return AppError.Validation(FieldError.Validation("to", "validation.date"));
        }

        if (!await db.Set<Tenant>().AnyAsync(tenant => tenant.Id == tenantId, cancellationToken).ConfigureAwait(false))
        {
            return AppError.NotFound();
        }

        var days = await db.Set<TenantUsageDaily>().AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.UsageDate >= begin && item.UsageDate <= end)
            .OrderBy(item => item.UsageDate)
            .Select(item => new TenantUsageDayDto(item.UsageDate, item.SmsCount, item.StorageBytes, item.AttachmentCount))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new TenantUsageDto(tenantId, begin, end, days.Sum(day => day.SmsCount), days);
    }

    /// <summary>所有租户在某个月（缺省当月）的用量概览：短信按月合计，存储取该月最后一次采集；按短信条数降序。</summary>
    public async Task<IReadOnlyList<TenantUsageOverviewItemDto>> GetOverviewAsync(int? year, int? month, CancellationToken cancellationToken)
    {
        var today = TodayOf(timeProvider.GetUtcNow());
        var first = year is >= 2000 and <= 2200 && month is >= 1 and <= 12 ? new DateOnly(year.Value, month.Value, 1) : new DateOnly(today.Year, today.Month, 1);
        var next = first.AddMonths(1);

        var usage = db.Set<TenantUsageDaily>().AsNoTracking().Where(item => item.UsageDate >= first && item.UsageDate < next);
        var rows = await (
            from tenant in db.Set<Tenant>().AsNoTracking()
            let latest = usage.Where(item => item.TenantId == tenant.Id).OrderByDescending(item => item.UsageDate).FirstOrDefault()
            select new TenantUsageOverviewItemDto(
                tenant.Id,
                tenant.Name,
                usage.Where(item => item.TenantId == tenant.Id).Sum(item => item.SmsCount),
                latest == null ? 0 : latest.StorageBytes,
                latest == null ? 0 : latest.AttachmentCount))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.OrderByDescending(item => item.SmsCount).ThenBy(item => item.TenantName, StringComparer.Ordinal)];
    }

    private static DateOnly TodayOf(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(DisplayOffset).DateTime);

    /// <summary>北京时间当日 0 点，换算成 UTC（Npgsql 只接受偏移为 0 的 timestamptz 参数）。</summary>
    private static DateTimeOffset StartOf(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), DisplayOffset).ToUniversalTime();
}
