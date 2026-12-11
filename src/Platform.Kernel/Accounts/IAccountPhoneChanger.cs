using BuildingBlocks.Errors;

namespace Platform.Kernel.Accounts;

/// <summary>验证码已发出：前端据此倒计时。</summary>
/// <param name="ResendAfterSeconds">多少秒后可重新获取。</param>
/// <param name="ExpiresInSeconds">验证码多少秒后过期。</param>
public sealed record PhoneCodeSent(int ResendAfterSeconds, int ExpiresInSeconds);

/// <summary>
/// 换绑手机号的平台层部分（BE-103，PRD F-A06；实现在 <c>Platform.Identity</c>）：向新手机号发验证码、校验验证码并把登录账号换到新号码（旧号码随之释放）。
/// 登录账号在平台层、用户资料在租户库，两者无法同一事务，调用方按「先改资料 → 再换账号 → 失败回滚 / 提交失败补偿」的次序使用（ADR 0045）。
/// </summary>
public interface IAccountPhoneChanger
{
    /// <summary>
    /// 向新手机号发送换绑验证码（与登录验证码同一套限流：同号 60 秒 1 次、每天 10 次，IP / 设备另有上限）。
    /// 新号码已被任何账号（含已停用的）占用返回 <c>auth.phone.occupied</c>，不显示占用方。
    /// </summary>
    Task<Result<PhoneCodeSent>> SendCodeAsync(Guid tenantId, string newPhone, string? clientIp, string? deviceId, CancellationToken cancellationToken);

    /// <summary>
    /// 校验验证码（并消费）后把用户的登录账号换成 <paramref name="newPhone"/>。账号不存在或不属于该租户返回 404；
    /// 验证码错误 / 过期 / 次数超限返回对应的 <c>auth.sms.*</c>；号码被占用返回 <c>auth.phone.occupied</c>。账号停用与否不影响换绑。
    /// </summary>
    Task<Result> ChangeAsync(Guid tenantId, Guid userId, string newPhone, string code, CancellationToken cancellationToken);

    /// <summary>把账号的手机号恢复成 <paramref name="phone"/>（不验证码）。只用于换绑提交失败后的补偿；账号不存在视为成功。</summary>
    Task<Result> RevertAsync(Guid userId, string phone, CancellationToken cancellationToken);
}
