using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Identity.Accounts;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.Messaging;

namespace Platform.Identity.Sms;

/// <summary>获取验证码的请求来源。<paramref name="ClientIp"/> / <paramref name="DeviceId"/> 只用于限流，可为空。</summary>
internal sealed record SmsCodeRequest(string Phone, string? ClientIp, string? DeviceId);

/// <summary>验证码已发出：前端据此倒计时。</summary>
/// <param name="ResendAfterSeconds">多少秒后可重新获取。</param>
/// <param name="ExpiresInSeconds">验证码多少秒后过期。</param>
public sealed record SmsCodeSent(int ResendAfterSeconds, int ExpiresInSeconds);

/// <summary>
/// 短信验证码的发送与校验（PRD F-A01 规则 2、3）。登录链路的一部分，运行在租户上下文建立之前，使用 <see cref="SystemDbContext"/>。
/// </summary>
/// <remarks>
/// 同一手机号的发送与校验以事务级咨询锁（<c>pg_advisory_xact_lock</c>）串行化：并发请求绕不过 60 秒间隔与日上限，
/// 也不会让同一验证码的错误次数少记。IP、设备维度的日上限不加锁，并发时可能略超，属于可接受的近似。
/// </remarks>
[PlatformOperation]
internal sealed partial class SmsVerificationService(
    SystemDbContext db,
    TenantUserAccountStore accounts,
    ISmsSender smsSender,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider,
    ILogger<SmsVerificationService> logger)
{
    /// <summary>发送验证码。手机号不存在或账号已停用时返回 <c>auth.login.unavailable</c>，不发短信，但同样计入限流。</summary>
    public async Task<Result<SmsCodeSent>> SendAsync(SmsCodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.CurrentValue.Sms;
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockPhoneAsync(request.Phone, cancellationToken).ConfigureAwait(false);

        if (await CheckRateLimitsAsync(request, settings, now, cancellationToken).ConfigureAwait(false) is { } limited)
        {
            return limited;
        }

        var verification = new SmsVerification
        {
            Id = Guid.CreateVersion7(),
            Phone = request.Phone,
            ClientIp = request.ClientIp,
            DeviceId = request.DeviceId,
            RequestedAt = now,
        };
        db.Add(verification);

        var account = await accounts.FindActiveByPhoneAsync(request.Phone, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return AuthErrors.LoginUnavailable;
        }

        var code = SmsCodeHasher.Generate();
        verification.TenantId = account.TenantId;
        verification.CodeHash = SmsCodeHasher.Hash(verification.Id, code);
        verification.ExpiresAt = now + settings.CodeLifetime;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // 在事务内发送：发送失败则整条记录回滚，不占用发送间隔与日上限
            await smsSender.SendVerificationCodeAsync(request.Phone, code, settings.CodeLifetime, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSendFailed(logger, exception);
            return new AppError(CommonErrors.DependencyUnavailable, detail: "短信发送失败");
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SmsCodeSent(ToSeconds(settings.ResendInterval), ToSeconds(settings.CodeLifetime));
    }

    /// <summary>
    /// 校验验证码并消费它，成功时返回账号身份。只有同一手机号最近一次发出的验证码有效；校验通过后再次确认账号仍处于启用状态。
    /// </summary>
    public async Task<Result<TenantUserIdentity>> VerifyAsync(string phone, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phone);
        ArgumentNullException.ThrowIfNull(code);
        var settings = options.CurrentValue.Sms;
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockPhoneAsync(phone, cancellationToken).ConfigureAwait(false);

        var verification = await db.Set<SmsVerification>()
            .Where(item => item.Phone == phone && item.CodeHash != null)
            .OrderByDescending(item => item.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (verification?.CodeHash is null || verification.ConsumedAt is not null)
        {
            return AuthErrors.SmsCodeInvalid;
        }

        if (verification.FailedAttempts >= settings.MaxAttempts)
        {
            return AuthErrors.SmsAttemptsExceeded;
        }

        if (now >= verification.ExpiresAt)
        {
            return AuthErrors.SmsCodeExpired;
        }

        if (!SmsCodeHasher.Matches(verification.Id, code, verification.CodeHash))
        {
            verification.FailedAttempts++;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return verification.FailedAttempts >= settings.MaxAttempts ? AuthErrors.SmsAttemptsExceeded : AuthErrors.SmsCodeInvalid;
        }

        verification.ConsumedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // 发码之后账号可能被停用；验证码照样消费掉，但不放行
        var account = await accounts.FindActiveByPhoneAsync(phone, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return account is null ? AuthErrors.LoginUnavailable : new TenantUserIdentity(account.TenantId, account.UserId);
    }

    private async Task<AppError?> CheckRateLimitsAsync(SmsCodeRequest request, SmsCodeOptions settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var requests = db.Set<SmsVerification>().AsNoTracking();

        var last = await requests.Where(item => item.Phone == request.Phone)
            .OrderByDescending(item => item.RequestedAt)
            .Select(item => (DateTimeOffset?)item.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (last is { } lastRequestedAt && now - lastRequestedAt < settings.ResendInterval)
        {
            var wait = settings.ResendInterval - (now - lastRequestedAt);
            return new AppError(AuthErrors.SmsRateLimited, new Dictionary<string, object?>(StringComparer.Ordinal) { ["seconds"] = ToSeconds(wait) });
        }

        var dayStart = StartOfDay(now, settings.TimeZone);
        var today = requests.Where(item => item.RequestedAt >= dayStart);

        if (await today.CountAsync(item => item.Phone == request.Phone, cancellationToken).ConfigureAwait(false) >= settings.PhoneDailyLimit)
        {
            return AuthErrors.SmsDailyLimitReached;
        }

        if (request.ClientIp is { } clientIp
            && await today.CountAsync(item => item.ClientIp == clientIp, cancellationToken).ConfigureAwait(false) >= settings.IpDailyLimit)
        {
            LogDailyLimit(logger, "ip");
            return AuthErrors.SmsDailyLimitReached;
        }

        if (request.DeviceId is { } deviceId
            && await today.CountAsync(item => item.DeviceId == deviceId, cancellationToken).ConfigureAwait(false) >= settings.DeviceDailyLimit)
        {
            LogDailyLimit(logger, "device");
            return AuthErrors.SmsDailyLimitReached;
        }

        return null;
    }

    private Task<int> LockPhoneAsync(string phone, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"sms:" + phone}, 0))", cancellationToken);

    /// <summary>按配置时区的自然日起点（PRD「每天上限」）。</summary>
    internal static DateTimeOffset StartOfDay(DateTimeOffset now, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var midnight = new DateTime(local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static int ToSeconds(TimeSpan span) => (int)Math.Ceiling(span.TotalSeconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "验证码短信发送失败")]
    private static partial void LogSendFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "获取验证码触发 {Dimension} 维度的日上限")]
    private static partial void LogDailyLimit(ILogger logger, string dimension);
}
