using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Identity.Operators;
using Platform.Identity.Sessions;
using Platform.Identity.Sms;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;

namespace Platform.Identity.Accounts;

/// <summary>
/// 手机号 + 密码登录与密码维护（租户用户与运营账号）。登录链路运行在租户上下文之前，使用 <see cref="SystemDbContext"/>。
/// 防暴力破解：连续输错 N 次锁定该账号的密码登录一段时间（验证码登录不受影响）；账号不存在、未设置密码、密码错误同一个错误码。
/// </summary>
[PlatformOperation]
internal sealed class PasswordService(
    SystemDbContext db,
    TenantUserAccountStore accounts,
    SmsVerificationService verifications,
    SessionService sessions,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>租户用户密码登录。同一手机号在多个租户都能通过密码校验时返回 <c>auth.login.factory_required</c>（给工厂代码即可区分）。</summary>
    public async Task<Result<TenantUserIdentity>> LoginAsync(string phone, string password, string? factoryCode, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue.Password;
        var now = timeProvider.GetUtcNow();
        var usable = await accounts.FindUsableByPhoneAsync(phone, factoryCode, cancellationToken).ConfigureAwait(false);
        if (usable.Count == 0)
        {
            PasswordHasher.Burn(password);
            return AuthErrors.PasswordInvalid;
        }

        var ids = usable.Select(account => account.Id).ToList();
        var tracked = await db.Set<TenantUserAccount>().Where(account => ids.Contains(account.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var open = tracked.Where(account => account.PasswordLockedUntil is null || account.PasswordLockedUntil <= now).ToList();
        if (open.Count == 0)
        {
            return AuthErrors.PasswordLocked;
        }

        var matched = open.Where(account => PasswordHasher.Verify(password, account.PasswordHash)).ToList();
        if (matched.Count == 0)
        {
            foreach (var account in open)
            {
                account.PasswordFailedAttempts++;
                if (account.PasswordFailedAttempts >= settings.MaxFailedAttempts)
                {
                    account.PasswordLockedUntil = now + settings.LockDuration;
                    account.PasswordFailedAttempts = 0;
                }
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return AuthErrors.PasswordInvalid;
        }

        if (matched.Count > 1)
        {
            return AuthErrors.LoginFactoryRequired;
        }

        var winner = matched[0];
        if (winner.PasswordFailedAttempts != 0 || winner.PasswordLockedUntil is not null)
        {
            winner.PasswordFailedAttempts = 0;
            winner.PasswordLockedUntil = null;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return new TenantUserIdentity(winner.TenantId, winner.UserId);
    }

    /// <summary>运营账号密码登录。</summary>
    public async Task<Result<OperatorAccount>> LoginOperatorAsync(string phone, string password, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue.Password;
        var now = timeProvider.GetUtcNow();
        var account = await db.Set<OperatorAccount>()
            .SingleOrDefaultAsync(item => item.Phone == phone && item.Status == OperatorAccount.ActiveStatus, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            PasswordHasher.Burn(password);
            return AuthErrors.PasswordInvalid;
        }

        if (account.PasswordLockedUntil > now)
        {
            return AuthErrors.PasswordLocked;
        }

        if (!PasswordHasher.Verify(password, account.PasswordHash))
        {
            account.PasswordFailedAttempts++;
            if (account.PasswordFailedAttempts >= settings.MaxFailedAttempts)
            {
                account.PasswordLockedUntil = now + settings.LockDuration;
                account.PasswordFailedAttempts = 0;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return AuthErrors.PasswordInvalid;
        }

        account.PasswordFailedAttempts = 0;
        account.PasswordLockedUntil = null;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return account;
    }

    /// <summary>登录后设置 / 修改本人密码：已有密码时须提供当前密码（输错同样计入锁定）。</summary>
    public async Task<Result> SetAsync(Guid userId, string? currentPassword, string? newPassword, CancellationToken cancellationToken)
    {
        if (PasswordHasher.Validate(newPassword, "newPassword") is { } weak)
        {
            return weak;
        }

        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AppError.NotFound();
        }

        if (await CheckCurrentAsync(account.PasswordHash, currentPassword, account, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return failure;
        }

        account.PasswordHash = PasswordHasher.Hash(newPassword!);
        account.PasswordFailedAttempts = 0;
        account.PasswordLockedUntil = null;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>忘记密码：手机号 + 短信验证码重置。成功后该用户的全部会话下线，并解除锁定。</summary>
    public async Task<Result> ResetAsync(string phone, string code, string? factoryCode, string? newPassword, CancellationToken cancellationToken)
    {
        if (PasswordHasher.Validate(newPassword, "newPassword") is { } weak)
        {
            return weak;
        }

        var verified = await verifications.VerifyAsync(phone, code, factoryCode, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(item => item.UserId == verified.Value.UserId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AuthErrors.LoginUnavailable;
        }

        account.PasswordHash = PasswordHasher.Hash(newPassword!);
        account.PasswordFailedAttempts = 0;
        account.PasswordLockedUntil = null;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await sessions.RevokeAllAsync(account.UserId, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>运营账号：登录后设置 / 修改密码。</summary>
    public async Task<Result> SetOperatorAsync(Guid operatorId, string? currentPassword, string? newPassword, CancellationToken cancellationToken)
    {
        if (PasswordHasher.Validate(newPassword, "newPassword") is { } weak)
        {
            return weak;
        }

        var account = await db.Set<OperatorAccount>().SingleOrDefaultAsync(item => item.Id == operatorId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AppError.NotFound();
        }

        var now = timeProvider.GetUtcNow();
        if (account.PasswordHash is not null)
        {
            if (account.PasswordLockedUntil > now)
            {
                return AuthErrors.PasswordLocked;
            }

            if (currentPassword is null || !PasswordHasher.Verify(currentPassword, account.PasswordHash))
            {
                account.PasswordFailedAttempts++;
                if (account.PasswordFailedAttempts >= options.CurrentValue.Password.MaxFailedAttempts)
                {
                    account.PasswordLockedUntil = now + options.CurrentValue.Password.LockDuration;
                    account.PasswordFailedAttempts = 0;
                }

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return AuthErrors.PasswordInvalid;
            }
        }

        account.PasswordHash = PasswordHasher.Hash(newPassword!);
        account.PasswordFailedAttempts = 0;
        account.PasswordLockedUntil = null;
        account.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>运营账号忘记密码：手机号 + 运营验证码重置，成功后全部会话下线。</summary>
    public async Task<Result> ResetOperatorAsync(string phone, string code, string? newPassword, CancellationToken cancellationToken)
    {
        if (PasswordHasher.Validate(newPassword, "newPassword") is { } weak)
        {
            return weak;
        }

        var verified = await verifications.VerifyOperatorAsync(phone, code, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        var account = await db.Set<OperatorAccount>().SingleAsync(item => item.Id == verified.Value.Id, cancellationToken).ConfigureAwait(false);
        account.PasswordHash = PasswordHasher.Hash(newPassword!);
        account.PasswordFailedAttempts = 0;
        account.PasswordLockedUntil = null;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await sessions.RevokeAllAsync(account.Id, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    private async Task<AppError?> CheckCurrentAsync(string? hash, string? currentPassword, TenantUserAccount account, CancellationToken cancellationToken)
    {
        if (hash is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (account.PasswordLockedUntil > now)
        {
            return new AppError(AuthErrors.PasswordLocked);
        }

        if (currentPassword is not null && PasswordHasher.Verify(currentPassword, hash))
        {
            return null;
        }

        var settings = options.CurrentValue.Password;
        account.PasswordFailedAttempts++;
        if (account.PasswordFailedAttempts >= settings.MaxFailedAttempts)
        {
            account.PasswordLockedUntil = now + settings.LockDuration;
            account.PasswordFailedAttempts = 0;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new AppError(AuthErrors.PasswordInvalid);
    }
}
