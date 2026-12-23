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
    /// 按手机号找可登录的账号（同一手机号可属于多个租户，给了工厂代码则只看该工厂）：账号启用，且所属租户可用（未停用、开通完成，PRD F-O07）。租户停用与账号停用同样不返回，
    /// 调用方一律按「账号不可用」处理，不暴露差异（PRD F-A01 规则 1）。
    /// </summary>
    public Task<IReadOnlyList<TenantUserAccount>> FindUsableByPhoneAsync(string phone, string? factoryCode, CancellationToken cancellationToken) =>
        FindUsableAsync(account => account.Phone == phone, factoryCode, cancellationToken);

    /// <summary>按微信 openid 找可登录的账号（绑定了该 openid 的启用账号）；规则同 <see cref="FindUsableByPhoneAsync"/>。</summary>
    public Task<IReadOnlyList<TenantUserAccount>> FindUsableByOpenIdAsync(string openId, string? factoryCode, CancellationToken cancellationToken) =>
        FindUsableAsync(account => account.WechatOpenId == openId, factoryCode, cancellationToken);

    private async Task<IReadOnlyList<TenantUserAccount>> FindUsableAsync(
        System.Linq.Expressions.Expression<Func<TenantUserAccount, bool>> predicate, string? factoryCode, CancellationToken cancellationToken)
    {
        var query = db.Set<TenantUserAccount>().AsNoTracking().Where(predicate).Where(account => account.Status == TenantUserAccount.ActiveStatus);
        if (!string.IsNullOrWhiteSpace(factoryCode))
        {
            if (await tenantAccess.FindByFactoryCodeAsync(factoryCode, cancellationToken).ConfigureAwait(false) is not { } factoryTenantId)
            {
                return [];
            }

            query = query.Where(account => account.TenantId == factoryTenantId);
        }

        var candidates = await query.OrderBy(account => account.CreatedAt).ThenBy(account => account.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var usable = new List<TenantUserAccount>(candidates.Count);
        foreach (var account in candidates)
        {
            if (await UsableAsync(account, cancellationToken).ConfigureAwait(false) is { } found)
            {
                usable.Add(found);
            }
        }

        return usable;
    }

    /// <summary>按用户找可登录的账号（续期、当前用户）；规则同 <see cref="FindUsableByPhoneAsync"/>。</summary>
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

    /// <summary>手机号是否已被该租户的任何账号（含已停用的）占用。</summary>
    public async Task<bool> PhoneExistsAsync(Guid tenantId, string phone, CancellationToken cancellationToken) =>
        await db.Set<TenantUserAccount>().AnyAsync(account => account.TenantId == tenantId && account.Phone == phone, cancellationToken).ConfigureAwait(false);

    async Task<bool> ITenantUserAccountRegistry.IsPhoneOccupiedAsync(Guid tenantId, string phone, CancellationToken cancellationToken) =>
        await PhoneExistsAsync(tenantId, phone, cancellationToken).ConfigureAwait(false);

    public async Task<Result> RegisterAsync(Guid tenantId, Guid userId, string phone, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(phone) is not { } normalized)
        {
            return AppError.Validation(FieldError.Validation("phone", "validation.pattern"));
        }

        if (await db.Set<TenantUserAccount>().AnyAsync(account => account.TenantId == tenantId && account.Phone == normalized, cancellationToken).ConfigureAwait(false))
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
            // 并发在同一租户登记同一手机号：唯一索引兜底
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
