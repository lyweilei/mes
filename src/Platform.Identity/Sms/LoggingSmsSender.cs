using Microsoft.Extensions.Logging;
using Platform.Kernel.Messaging;

namespace Platform.Identity.Sms;

/// <summary>
/// 只写日志、不真正发送的短信发送器，供本地开发与测试使用：验证码出现在日志里（手机号由日志脱敏）。
/// 生产环境禁止使用，装配时检查（ADR 0008）。
/// </summary>
internal sealed partial class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    public Task SendVerificationCodeAsync(string phone, string code, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        LogCode(logger, phone, code, (int)lifetime.TotalMinutes);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "【开发短信】{Phone} 的登录验证码为 {Code}，{Minutes} 分钟内有效")]
    private static partial void LogCode(ILogger logger, string phone, string code, int minutes);
}
