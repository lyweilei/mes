using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.Messaging;

namespace Platform.Identity.Sms;

/// <summary>获取验证码的请求来源。<paramref name="ClientIp"/> / <paramref name="DeviceId"/> 只用于限流，可为空。</summary>
internal sealed record SmsCodeRequest(string Phone, string? ClientIp, string? DeviceId, string? FactoryCode = null);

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
    OperatorAccountStore operators,
    ISmsSender smsSender,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider,
    ILogger<SmsVerificationService> logger)
{
    /// <summary>发送验证码。手机号不存在或账号已停用时返回 <c>auth.login.unavailable</c>，不发短信，但同样计入限流。</summary>
    public Task<Result<SmsCodeSent>> SendAsync(SmsCodeRequest request, CancellationToken cancellationToken) =>
        SendCoreAsync(request, changeForTenant: null, operatorLogin: false, cancellationToken);

    /// <summary>
    /// 向运营账号发送登录验证码（BE-401）：手机号不是启用的运营账号返回 <c>auth.login.unavailable</c>，不发短信，但同样计入限流。
    /// 验证码不记租户（不计入任何租户的短信用量），也只能用于运营登录，不能拿去登录租户。
    /// </summary>
    public Task<Result<SmsCodeSent>> SendOperatorLoginAsync(SmsCodeRequest request, CancellationToken cancellationToken) =>
        SendCoreAsync(request, changeForTenant: null, operatorLogin: true, cancellationToken);

    /// <summary>
    /// 向换绑的新手机号发送验证码（BE-103）：新号码不是已有账号，所以不要求账号存在，反而要求它<b>没有被占用</b>（含已停用的账号）；
    /// 被占用返回 <c>auth.phone.occupied</c>，同样计入限流。验证码记在 <paramref name="tenantId"/> 名下（短信用量按租户统计）。
    /// </summary>
    public Task<Result<SmsCodeSent>> SendPhoneChangeAsync(Guid tenantId, SmsCodeRequest request, CancellationToken cancellationToken) =>
        SendCoreAsync(request, tenantId, operatorLogin: false, cancellationToken);

    private async Task<Result<SmsCodeSent>> SendCoreAsync(SmsCodeRequest request, Guid? changeForTenant, bool operatorLogin, CancellationToken cancellationToken)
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

        Guid? tenantId;
        if (operatorLogin)
        {
            if (await operators.FindActiveByPhoneAsync(request.Phone, cancellationToken).ConfigureAwait(false) is null)
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return AuthErrors.LoginUnavailable;
            }

            tenantId = null;
        }
        else if (changeForTenant is { } changing)
        {
            tenantId = changing;
            if (await accounts.PhoneExistsAsync(changing, request.Phone, cancellationToken).ConfigureAwait(false))
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return AuthErrors.PhoneOccupied;
            }
        }
        else
        {
            // 同一手机号属于多个租户时验证码记在第一个租户名下（短信用量统计）；登录归属由校验时的工厂代码决定
            var usable = await accounts.FindUsableByPhoneAsync(request.Phone, request.FactoryCode, cancellationToken).ConfigureAwait(false);
            if (usable.Count == 0)
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return AuthErrors.LoginUnavailable;
            }

            tenantId = usable[0].TenantId;
        }

        var code = SmsCodeHasher.Generate();
        verification.TenantId = tenantId;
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
    public async Task<Result<TenantUserIdentity>> VerifyAsync(string phone, string code, string? factoryCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phone);
        ArgumentNullException.ThrowIfNull(code);
        var settings = options.CurrentValue.Sms;
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockPhoneAsync(phone, cancellationToken).ConfigureAwait(false);

        if (await ConsumeAsync(phone, code, operatorLogin: false, settings, now, transaction, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return failure;
        }

        // 发码之后账号可能被停用；验证码照样消费掉，但不放行
        var usable = await accounts.FindUsableByPhoneAsync(phone, factoryCode, cancellationToken).ConfigureAwait(false);
        if (usable.Count > 1)
        {
            // 手机号属于多个租户而没给（或没选定）工厂代码：不提交，验证码不消费，补上工厂代码后可继续用同一个验证码
            return AuthErrors.LoginFactoryRequired;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return usable.Count == 0 ? AuthErrors.LoginUnavailable : new TenantUserIdentity(usable[0].TenantId, usable[0].UserId);
    }

    /// <summary>只校验并消费验证码，不看账号（换绑的新号码还没有账号，BE-103）。</summary>
    public async Task<Result> VerifyCodeAsync(string phone, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phone);
        ArgumentNullException.ThrowIfNull(code);
        var settings = options.CurrentValue.Sms;
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockPhoneAsync(phone, cancellationToken).ConfigureAwait(false);

        if (await ConsumeAsync(phone, code, operatorLogin: false, settings, now, transaction, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return failure;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>校验运营登录验证码并消费它，成功时返回启用的运营账号；发码之后账号被停用则验证码照样消费、但不放行。</summary>
    internal async Task<Result<OperatorAccount>> VerifyOperatorAsync(string phone, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phone);
        ArgumentNullException.ThrowIfNull(code);
        var settings = options.CurrentValue.Sms;
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockPhoneAsync(phone, cancellationToken).ConfigureAwait(false);

        if (await ConsumeAsync(phone, code, operatorLogin: true, settings, now, transaction, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return failure;
        }

        var account = await operators.FindActiveByPhoneAsync(phone, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return account is null ? AuthErrors.LoginUnavailable : account;
    }

    /// <summary>
    /// 在已加锁的事务里校验验证码：成功返回 <see langword="null"/>（已标记消费，由调用方提交）；失败返回错误
    /// （错误次数的累加在这里先行提交，其余失败不改任何数据）。
    /// </summary>
    private async Task<AppError?> ConsumeAsync(
        string phone, string code, bool operatorLogin, SmsCodeOptions settings, DateTimeOffset now, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        // 运营登录与租户登录的验证码互不通用：运营验证码不记租户（TenantId 为空），租户的（含换绑）都记租户。
        // 同一手机号既是运营账号又是租户用户时，一边获取的验证码不能拿去登录另一边
        var verification = await db.Set<SmsVerification>()
            .Where(item => item.Phone == phone && item.CodeHash != null && (item.TenantId == null) == operatorLogin)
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
        return null;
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
