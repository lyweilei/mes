using BuildingBlocks.Errors;

namespace Platform.Kernel.Accounts;

/// <summary>
/// 当前账号的二次验证（BE-407，PRD F-O06「导出操作需二次验证」；实现在 <c>Platform.Identity</c>）：向<b>账号自己的手机号</b>发验证码，
/// 并校验这条验证码。用于已登录用户执行高风险操作（如全量数据导出）前再证明一次「是本人在操作」。
/// 验证码与登录共用同一套限流（同号 60 秒 1 次、每天 10 次）和防爆破（5 分钟有效、最多 5 次、用过即作废）。
/// </summary>
public interface IAccountReverifier
{
    /// <summary>向用户账号绑定的手机号发送验证码；账号不存在或已停用返回 <c>auth.login.unavailable</c>（不发短信）。</summary>
    Task<Result<PhoneCodeSent>> SendCodeAsync(Guid tenantId, Guid userId, string? clientIp, string? deviceId, CancellationToken cancellationToken);

    /// <summary>校验验证码并消费它：验证码错误 / 过期 / 次数超限返回对应的 <c>auth.sms.*</c>；账号不存在或已停用返回 <c>auth.login.unavailable</c>。</summary>
    Task<Result> VerifyAsync(Guid tenantId, Guid userId, string code, CancellationToken cancellationToken);
}
