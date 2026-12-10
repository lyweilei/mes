namespace Platform.Kernel.Messaging;

/// <summary>
/// 短信发送抽象（BE-006）。具体服务商由宿主装配时选择；开发、测试环境使用只写日志的实现，生产环境必须接入真实服务商。
/// </summary>
/// <remarks>发送失败抛出异常；调用方把它转成 <c>common.dependency.unavailable</c>（503）。</remarks>
public interface ISmsSender
{
    /// <summary>发送登录验证码。</summary>
    /// <param name="phone">11 位手机号。</param>
    /// <param name="code">6 位数字验证码。</param>
    /// <param name="lifetime">有效期，用于短信模板中的「N 分钟内有效」。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task SendVerificationCodeAsync(string phone, string code, TimeSpan lifetime, CancellationToken cancellationToken);
}
