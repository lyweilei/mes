using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Identity.Sessions;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace Platform.Identity.Accounts;

/// <summary>登录账号的身份信息：令牌据此签发 <c>sub</c> 与 <c>tenant_id</c>。</summary>
public sealed record TenantUserIdentity(Guid TenantId, Guid UserId);

/// <summary>
/// 平台层登录账号的读写。登录链路在建立租户上下文之前按手机号定位租户，只能用 BYPASSRLS 的 <see cref="SystemDbContext"/>（方案 §3.6）。
/// </summary>
[PlatformOperation]
internal sealed class TenantUserAccountStore(SystemDbContext db, SessionService sessions, ITenantAccessPolicy tenantAccess, TimeProvider timeProvider) : ITenantUserAccountRegistry, ITenantSessionRevoker
{
    private const string UniqueViolation = "23505";

    /// <summary>
    /// 按手机号找可登录的账号：账号启用，且所属租户可用（未停用、开通完成，PRD F-O07）。租户停用与账号停用同样返回空，
    /// 调用方一律按「账号不可用」处理，不暴露差异（PRD F-A01 规则 1）。
    /// </summary>
    public async Task<TenantUserAccount?> FindActiveByPhoneAsync(string phone, CancellationToken cancellationToken)
    {
        var account = await db.Set<TenantUserAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.Phone == phone && account.Status == TenantUserAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);
        return await UsableAsync(account, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>按用户找可登录的账号（续期、当前用户）；规则同 <see cref="FindActiveByPhoneAsync"/>。</summary>
    public async Task<TenantUserAccount?> FindActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        var account = await db.Set<TenantUserAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.UserId == userId && account.Status == TenantUserAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);
        return await UsableAsync(account, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>下线租户下全部账号的全部会话（租户停用，PRD F-O07）。</summary>
    public async Task<int> RevokeAllAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var userIds = await db.Set<TenantUserAccount>().AsNoTracking()
            .Where(account => account.TenantId == tenantId)
            .Select(account => account.UserId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var count = 0;
        foreach (var userId in userIds)
        {
            count += await sessions.RevokeAllAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    private async Task<TenantUserAccount?> UsableAsync(TenantUserAccount? account, CancellationToken cancellationToken) =>
        account is not null && await tenantAccess.IsUsableAsync(account.TenantId, cancellationToken).ConfigureAwait(false) ? account : null;

    /// <summary>手机号是否已被任何账号（含已停用的）占用。</summary>
    public async Task<bool> PhoneExistsAsync(string phone, CancellationToken cancellationToken) =>
        await db.Set<TenantUserAccount>().AnyAsync(account => account.Phone == phone, cancellationToken).ConfigureAwait(false);

    async Task<bool> ITenantUserAccountRegistry.IsPhoneOccupiedAsync(string phone, CancellationToken cancellationToken) =>
        await PhoneExistsAsync(phone, cancellationToken).ConfigureAwait(false);

    public async Task<Result> RegisterAsync(Guid tenantId, Guid userId, string phone, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(phone) is not { } normalized)
        {
            return AppError.Validation(FieldError.Validation("phone", "validation.pattern"));
        }

        if (await db.Set<TenantUserAccount>().AnyAsync(account => account.Phone == normalized, cancellationToken).ConfigureAwait(false))
        {
            return AuthErrors.PhoneOccupied;
        }

        var now = timeProvider.GetUtcNow();
        db.Add(new TenantUserAccount
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            UserId = userId,
            Phone = normalized,
            Status = TenantUserAccount.ActiveStatus,
            CreatedAt = now,
            UpdatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // 并发登记同一手机号：唯一索引兜底
            db.ChangeTracker.Clear();
            return AuthErrors.PhoneOccupied;
        }

        return Result.Ok();
    }

    public async Task<Result> SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken)
    {
        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(account => account.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AppError.NotFound();
        }

        account.Status = enabled ? TenantUserAccount.ActiveStatus : TenantUserAccount.DisabledStatus;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // 停用后该用户全部会话立即失效（PRD F-A05）；重新启用不恢复，需要重新登录
        if (!enabled)
        {
            await sessions.RevokeAllAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok();
    }

    public async Task<Result> UnregisterAsync(Guid userId, CancellationToken cancellationToken)
    {
        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(account => account.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (account is not null)
        {
            db.Remove(account);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok();
    }
}
