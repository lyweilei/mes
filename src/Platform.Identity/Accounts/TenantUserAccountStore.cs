using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;

namespace Platform.Identity.Accounts;

/// <summary>登录账号的身份信息：令牌据此签发 <c>sub</c> 与 <c>tenant_id</c>。</summary>
public sealed record TenantUserIdentity(Guid TenantId, Guid UserId);

/// <summary>
/// 登录账号的维护入口（扩展点）：基础资料【用户】（BE-102）新增、停用、换绑手机号时经由它同步平台层账号，
/// 租户开通（BE-402）经由它创建管理员账号。
/// </summary>
public interface ITenantUserAccountRegistry
{
    /// <summary>登记账号。手机号已被任何账号（含已停用的）占用时返回 <c>auth.phone.occupied</c>，不显示占用方（PRD F-A06）。</summary>
    Task<Result> RegisterAsync(Guid tenantId, Guid userId, string phone, CancellationToken cancellationToken);

    /// <summary>启用或停用账号。停用后不能登录、不能刷新令牌（PRD F-A05）。账号不存在返回 404。</summary>
    Task<Result> SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken);
}

/// <summary>
/// 平台层登录账号的读写。登录链路在建立租户上下文之前按手机号定位租户，只能用 BYPASSRLS 的 <see cref="SystemDbContext"/>（方案 §3.6）。
/// </summary>
[PlatformOperation]
internal sealed class TenantUserAccountStore(SystemDbContext db, TimeProvider timeProvider) : ITenantUserAccountRegistry
{
    private const string UniqueViolation = "23505";

    public async Task<TenantUserAccount?> FindActiveByPhoneAsync(string phone, CancellationToken cancellationToken) =>
        await db.Set<TenantUserAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.Phone == phone && account.Status == TenantUserAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);

    public async Task<TenantUserAccount?> FindActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Set<TenantUserAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.UserId == userId && account.Status == TenantUserAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);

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
        return Result.Ok();
    }
}
