using System.Globalization;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Platform.TenantManagement.Tenants;

/// <summary>一轮到期扫描的结果。</summary>
/// <param name="Reminded">本轮发出到期提醒的租户数。</param>
/// <param name="Disabled">本轮因宽限期满自动停用的租户数。</param>
/// <param name="SessionsRevoked">本轮补做会话下线的租户数（停用时下线失败的补偿，含上面自动停用的）。</param>
public sealed record TenantSweepResult(int Reminded, int Disabled, int SessionsRevoked);

/// <summary>
/// 租户的到期与停用（BE-404，PRD F-O04、F-O07）：到期前一个月站内提醒租户管理员；到期后宽限期（默认 15 天）内照常使用，期满自动停用；
/// 运营可延期、手工停用与重新开启；停用时租户全部会话立即失效，数据与配置原样保留。
/// 租户只有开启 / 停用两种状态：到期与宽限只是由有效期推出的时间点（<see cref="TenantDto.GraceEndsAt"/>），不是第三种状态。
/// </summary>
[PlatformOperation]
internal sealed partial class TenantLifecycleService(
    SystemDbContext db,
    TenantService tenants,
    IServiceScopeFactory scopeFactory,
    ITenantSessionRevoker sessions,
    IOperatorAuditLog audit,
    IOptions<TenantManagementOptions> options,
    TimeProvider timeProvider,
    ILogger<TenantLifecycleService> logger)
{
    /// <summary>提醒里的日期按北京时间显示（产品面向国内工厂）。</summary>
    private static readonly TimeSpan _displayOffset = TimeSpan.FromHours(8);

    /// <summary>每个租户在一轮扫描里的失败互不影响，一轮最多处理的租户数（防止异常数据拖垮一轮）。</summary>
    private const int MaxPerSweep = 500;

    /// <summary>发送提醒的认领时限：超过它仍未完成视为实例中断，可被重新认领。</summary>
    private static readonly TimeSpan _reminderClaimTimeout = TimeSpan.FromMinutes(10);

    /// <summary>延期：把有效期改成更晚的时间。租户不存在返回 404；新有效期不晚于当前返回 400（<c>validUntil</c> 字段错误）。延期不会自动开启已停用的租户。</summary>
    public async Task<Result<TenantDto>> ExtendAsync(Guid actorId, Guid tenantId, ExtendTenantRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ValidUntil is null)
        {
            return AppError.Validation(FieldError.Validation("validUntil", "validation.required"));
        }

        var until = request.ValidUntil.Value.ToUniversalTime();
        if (until > TenantManagementModel.MaxValidUntil)
        {
            return AppError.Validation(FieldError.Validation("validUntil", "validation.date"));
        }

        var current = await db.Set<Tenant>().AsNoTracking().Where(tenant => tenant.Id == tenantId).Select(tenant => (DateTimeOffset?)tenant.ValidUntil)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return AppError.NotFound();
        }

        // 条件更新：并发的两次延期不会把有效期改短
        var now = timeProvider.GetUtcNow();
        var updated = await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId && tenant.ValidUntil < until)
            .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.ValidUntil, until).SetProperty(tenant => tenant.UpdatedAt, now), cancellationToken)
            .ConfigureAwait(false);
        if (updated == 0)
        {
            return AppError.Validation(FieldError.Validation("validUntil", "validation.date"));
        }

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.TenantExtend, TenantService.TargetType, tenantId.ToString(), $"from={Format(current.Value)}; to={Format(until)}"),
            cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 手工停用：租户全部会话立即失效，数据保留。已停用的租户重复停用会再次下线会话（上次下线中途失败时可补上），停用原因与时间不变。
    /// </summary>
    public async Task<Result<TenantDto>> DisableAsync(Guid actorId, Guid tenantId, CancellationToken cancellationToken)
    {
        if (!await db.Set<Tenant>().AnyAsync(tenant => tenant.Id == tenantId, cancellationToken).ConfigureAwait(false))
        {
            return AppError.NotFound();
        }

        var changed = await MarkDisabledAsync(tenantId, DisableReasons.Manual, cancellationToken).ConfigureAwait(false);
        if (changed)
        {
            await audit.WriteAsync(actorId, new OperatorAuditEntry(OperatorAuditActions.TenantDisable, TenantService.TargetType, tenantId.ToString()), cancellationToken).ConfigureAwait(false);
        }

        await RevokeSessionsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 重新开启：恢复后数据与配置不变，用户重新登录即可。已超过有效期与宽限期的租户返回 <c>ops.tenant.expired</c>（开启也会被下一轮扫描立刻停用，须先延期）。
    /// 已开启的租户重复开启视为成功。
    /// </summary>
    public async Task<Result<TenantDto>> EnableAsync(Guid actorId, Guid tenantId, CancellationToken cancellationToken)
    {
        var state = await db.Set<Tenant>().AsNoTracking().Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new { tenant.ValidUntil, tenant.Status, tenant.SessionsRevokedAt })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return AppError.NotFound();
        }

        var now = timeProvider.GetUtcNow();
        if (state.ValidUntil.AddDays(options.Value.GraceDays) <= now)
        {
            return TenantErrors.Expired;
        }

        // 停用时的会话下线若还没做完，先做完再开启：否则开启后补偿不再处理它，停用前的会话会重新可用
        if (state.Status == Tenant.DisabledStatus && state.SessionsRevokedAt is null)
        {
            await RevokeSessionsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        }

        var changed = await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId && tenant.Status == Tenant.DisabledStatus)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(tenant => tenant.Status, Tenant.ActiveStatus)
                    .SetProperty(tenant => tenant.DisabledAt, (DateTimeOffset?)null)
                    .SetProperty(tenant => tenant.DisabledReason, (string?)null)
                    .SetProperty(tenant => tenant.UpdatedAt, now),
                cancellationToken).ConfigureAwait(false);
        if (changed > 0)
        {
            await audit.WriteAsync(actorId, new OperatorAuditEntry(OperatorAuditActions.TenantEnable, TenantService.TargetType, tenantId.ToString()), cancellationToken).ConfigureAwait(false);
        }

        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 一轮到期扫描：① 宽限期已满的开启租户自动停用并下线会话；② 补做停用后未下线完的会话；③ 进入「到期前一个月」的租户提醒管理员（每个有效期只提醒一次）。
    /// 幂等，多实例同时扫描也不会重复停用或重复提醒（条件更新认领）。单个租户失败只记日志，不影响其他租户。
    /// </summary>
    public async Task<TenantSweepResult> SweepAsync(CancellationToken cancellationToken)
    {
        var disabled = await DisableExpiredAsync(cancellationToken).ConfigureAwait(false);
        var revoked = await RevokePendingSessionsAsync(cancellationToken).ConfigureAwait(false);
        var reminded = await RemindExpiringAsync(cancellationToken).ConfigureAwait(false);
        return new TenantSweepResult(reminded, disabled, revoked);
    }

    private async Task<int> DisableExpiredAsync(CancellationToken cancellationToken)
    {
        var graceCutoff = timeProvider.GetUtcNow().AddDays(-options.Value.GraceDays);
        var due = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Status == Tenant.ActiveStatus && tenant.ValidUntil <= graceCutoff)
            .OrderBy(tenant => tenant.ValidUntil).Select(tenant => tenant.Id).Take(MaxPerSweep)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var count = 0;
        foreach (var tenantId in due)
        {
            try
            {
                // 认领时再核对一次：期间被延期的租户不会被误停
                if (await MarkDisabledAsync(tenantId, DisableReasons.Expired, cancellationToken, requireExpiredBefore: graceCutoff).ConfigureAwait(false))
                {
                    count++;
                    await audit.WriteAsync(null, new OperatorAuditEntry(OperatorAuditActions.TenantAutoDisable, TenantService.TargetType, tenantId.ToString(), "reason=expired"), cancellationToken).ConfigureAwait(false);
                    LogAutoDisabled(logger, tenantId);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogSweepFailed(logger, exception, tenantId, "disable");
            }
        }

        return count;
    }

    private async Task<int> RevokePendingSessionsAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Status == Tenant.DisabledStatus && tenant.SessionsRevokedAt == null)
            .Select(tenant => tenant.Id).Take(MaxPerSweep)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var count = 0;
        foreach (var tenantId in pending)
        {
            try
            {
                await RevokeSessionsAsync(tenantId, cancellationToken).ConfigureAwait(false);
                count++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogSweepFailed(logger, exception, tenantId, "revoke");
            }
        }

        return count;
    }

    private async Task<int> RemindExpiringAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var horizon = now.AddDays(options.Value.ReminderDays);
        var claimExpiredBefore = now - _reminderClaimTimeout;
        var due = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Status == Tenant.ActiveStatus
                && tenant.ProvisionStatus == ProvisionStatuses.Succeeded
                && tenant.ValidUntil <= horizon
                && (tenant.ExpiryRemindedFor == null || tenant.ExpiryRemindedFor != tenant.ValidUntil)
                && (tenant.ExpiryReminderClaimedAt == null || tenant.ExpiryReminderClaimedAt < claimExpiredBefore))
            .OrderBy(tenant => tenant.ValidUntil).Take(MaxPerSweep)
            .Select(tenant => new { tenant.Id, tenant.ValidUntil })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var count = 0;
        foreach (var item in due)
        {
            try
            {
                // 先认领（带时间）再发送：多实例同时扫描只有一个能发；认领超时（进程中断）后可被重新认领，不会漏发
                var claimed = await db.Set<Tenant>()
                    .Where(tenant => tenant.Id == item.Id && tenant.ValidUntil == item.ValidUntil && tenant.Status == Tenant.ActiveStatus
                        && (tenant.ExpiryRemindedFor == null || tenant.ExpiryRemindedFor != item.ValidUntil)
                        && (tenant.ExpiryReminderClaimedAt == null || tenant.ExpiryReminderClaimedAt < claimExpiredBefore))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.ExpiryReminderClaimedAt, now), cancellationToken)
                    .ConfigureAwait(false);
                if (claimed == 0)
                {
                    continue;
                }

                try
                {
                    await SendReminderAsync(item.Id, item.ValidUntil, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await ReleaseClaimAsync(item.Id, remindedFor: null).ConfigureAwait(false);
                    throw;
                }

                // 发送成功才记为已提醒；这一步之前进程中断，认领超时后会重发（至少一次，不会漏）
                await ReleaseClaimAsync(item.Id, item.ValidUntil).ConfigureAwait(false);
                count++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogSweepFailed(logger, exception, item.Id, "remind");
            }
        }

        return count;
    }

    private async Task ReleaseClaimAsync(Guid tenantId, DateTimeOffset? remindedFor)
    {
        var tenants = db.Set<Tenant>().Where(tenant => tenant.Id == tenantId);
        if (remindedFor is { } validUntil)
        {
            await tenants.ExecuteUpdateAsync(
                setters => setters.SetProperty(tenant => tenant.ExpiryReminderClaimedAt, (DateTimeOffset?)null).SetProperty(tenant => tenant.ExpiryRemindedFor, validUntil),
                CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await tenants.ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.ExpiryReminderClaimedAt, (DateTimeOffset?)null), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task SendReminderAsync(Guid tenantId, DateTimeOffset validUntil, CancellationToken cancellationToken)
    {
        // 站内消息属于租户：在该租户的独立作用域里发给租户管理员角色的成员
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);

        var admins = await scope.ServiceProvider.GetRequiredService<IRoleProvisioning>()
            .GetPresetRoleUserIdsAsync(PresetRoles.Admin, cancellationToken).ConfigureAwait(false);
        var graceDays = options.Value.GraceDays;
        await scope.ServiceProvider.GetRequiredService<INotificationService>().SendAsync(
            new NotificationRequest
            {
                Recipients = admins,
                TitleKey = ExpiringTitleKey,
                BodyKey = ExpiringBodyKey,
                Args = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["validUntil"] = FormatDate(validUntil),
                    ["graceEndsAt"] = FormatDate(validUntil.AddDays(graceDays)),
                    ["graceDays"] = graceDays.ToString(CultureInfo.InvariantCulture),
                },
                Category = "system",
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 置为停用：只有开启的租户会变更（并记下原因与时间、清空「会话已下线」标记）。<paramref name="requireExpiredBefore"/> 有值时还要求有效期不晚于它（自动停用的二次核对）。
    /// 返回是否真的发生了状态变更。
    /// </summary>
    private async Task<bool> MarkDisabledAsync(Guid tenantId, string reason, CancellationToken cancellationToken, DateTimeOffset? requireExpiredBefore = null)
    {
        var now = timeProvider.GetUtcNow();
        var cutoff = requireExpiredBefore ?? DateTimeOffset.MaxValue;
        var changed = await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId && tenant.Status == Tenant.ActiveStatus && tenant.ValidUntil <= cutoff)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(tenant => tenant.Status, Tenant.DisabledStatus)
                    .SetProperty(tenant => tenant.DisabledAt, now)
                    .SetProperty(tenant => tenant.DisabledReason, reason)
                    .SetProperty(tenant => tenant.SessionsRevokedAt, (DateTimeOffset?)null)
                    .SetProperty(tenant => tenant.UpdatedAt, now),
                cancellationToken).ConfigureAwait(false);
        if (changed == 0)
        {
            return false;
        }

        // 停用立即生效（登录、续期已被拒绝）；会话下线失败时留着「未下线」标记，由下一轮扫描补做
        try
        {
            await RevokeSessionsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSweepFailed(logger, exception, tenantId, "revoke");
        }

        return true;
    }

    private async Task RevokeSessionsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        await sessions.RevokeAllAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId && tenant.Status == Tenant.DisabledStatus)
            .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.SessionsRevokedAt, now), cancellationToken).ConfigureAwait(false);
    }

    private static string Format(DateTimeOffset time) => time.ToString("O", CultureInfo.InvariantCulture);

    private static string FormatDate(DateTimeOffset time) => time.ToOffset(_displayOffset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>到期提醒的消息标题资源键（规范 05，文案在 <c>kernel.json</c>）。</summary>
    public const string ExpiringTitleKey = "ui.kernel.notification.tenant_expiring.title";

    /// <summary>到期提醒的消息正文资源键；参数 <c>validUntil</c>、<c>graceEndsAt</c>、<c>graceDays</c>。</summary>
    public const string ExpiringBodyKey = "ui.kernel.notification.tenant_expiring.body";

    [LoggerMessage(Level = LogLevel.Information, Message = "租户 {TenantId} 宽限期已满，自动停用")]
    private static partial void LogAutoDisabled(ILogger logger, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Error, Message = "租户 {TenantId} 到期扫描（{Phase}）失败，下一轮重试")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception, Guid tenantId, string phase);
}
