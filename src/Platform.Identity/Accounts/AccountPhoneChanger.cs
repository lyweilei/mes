using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Identity.Sms;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;

namespace Platform.Identity.Accounts;

/// <summary>换绑手机号的平台层实现（BE-103，ADR 0045）：新号码验证码走登录同一套发送与校验（<see cref="SmsVerificationService"/>），账号换号在平台层 <c>tenant_user_account</c>。</summary>
[PlatformOperation]
internal sealed class AccountPhoneChanger(
    SystemDbContext db,
    TenantUserAccountStore accounts,
    SmsVerificationService verifications,
    TimeProvider timeProvider) : IAccountPhoneChanger
{
    private const string UniqueViolation = "23505";

    public async Task<Result<PhoneCodeSent>> SendCodeAsync(Guid tenantId, string newPhone, string? clientIp, string? deviceId, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(newPhone) is not { } phone)
        {
            return AppError.Validation(FieldError.Validation("newPhone", "validation.pattern"));
        }

        var sent = await verifications.SendPhoneChangeAsync(tenantId, new SmsCodeRequest(phone, clientIp, deviceId), cancellationToken).ConfigureAwait(false);
        return sent.IsSuccess ? new PhoneCodeSent(sent.Value.ResendAfterSeconds, sent.Value.ExpiresInSeconds) : sent.Error;
    }

    public async Task<Result> ChangeAsync(Guid tenantId, Guid userId, string newPhone, string code, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(newPhone) is not { } phone)
        {
            return AppError.Validation(FieldError.Validation("newPhone", "validation.pattern"));
        }

        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(item => item.UserId == userId && item.TenantId == tenantId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return AppError.NotFound();
        }

        if (await accounts.PhoneExistsAsync(tenantId, phone, cancellationToken).ConfigureAwait(false))
        {
            return AuthErrors.PhoneOccupied;
        }

        // 号码可用之后才消费验证码，免得因为号码被占用白白作废一条
        var verified = await verifications.VerifyCodeAsync(phone, code, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        account.Phone = phone;
        account.UpdatedAt = timeProvider.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // 并发换到同一号码：唯一索引兜底
            db.ChangeTracker.Clear();
            return AuthErrors.PhoneOccupied;
        }

        return Result.Ok();
    }

    public async Task<Result> RevertAsync(Guid userId, string phone, CancellationToken cancellationToken)
    {
        var account = await db.Set<TenantUserAccount>().SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (account is not null && account.Phone != phone)
        {
            account.Phone = phone;
            account.UpdatedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result.Ok();
    }
}
