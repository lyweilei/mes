using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Identity.Sms;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;

namespace Platform.Identity.Accounts;

/// <summary>二次验证的平台层实现（BE-407，ADR 0090）：验证码发给账号自己的手机号，发送与校验复用登录那一套（<see cref="SmsVerificationService"/>）。</summary>
[PlatformOperation]
internal sealed class AccountReverifier(SystemDbContext db, SmsVerificationService verifications) : IAccountReverifier
{
    public async Task<Result<PhoneCodeSent>> SendCodeAsync(Guid tenantId, Guid userId, string? clientIp, string? deviceId, CancellationToken cancellationToken)
    {
        var account = await FindActiveAsync(tenantId, userId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AuthErrors.LoginUnavailable;
        }

        var sent = await verifications.SendAsync(new SmsCodeRequest(account.Phone, clientIp, deviceId), cancellationToken).ConfigureAwait(false);
        return sent.IsSuccess ? new PhoneCodeSent(sent.Value.ResendAfterSeconds, sent.Value.ExpiresInSeconds) : sent.Error;
    }

    public async Task<Result> VerifyAsync(Guid tenantId, Guid userId, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        var account = await FindActiveAsync(tenantId, userId, cancellationToken).ConfigureAwait(false);
        return account is null ? AuthErrors.LoginUnavailable : await verifications.VerifyCodeAsync(account.Phone, code.Trim(), cancellationToken).ConfigureAwait(false);
    }

    private Task<TenantUserAccount?> FindActiveAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken) =>
        db.Set<TenantUserAccount>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.TenantId == tenantId && item.UserId == userId && item.Status == TenantUserAccount.ActiveStatus, cancellationToken);
}
