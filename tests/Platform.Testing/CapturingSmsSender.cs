using System.Collections.Concurrent;
using Platform.Kernel.Messaging;

namespace Platform.Testing;

/// <summary>测试用短信发送器：记下发给每个号码的验证码，测试据此完成「收到验证码」这一步。</summary>
public sealed class CapturingSmsSender : ISmsSender
{
    private readonly ConcurrentDictionary<string, List<string>> _codes = new(StringComparer.Ordinal);

    public Task SendVerificationCodeAsync(string phone, string code, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        _codes.AddOrUpdate(phone, _ => [code], (_, list) => [.. list, code]);
        return Task.CompletedTask;
    }

    public IReadOnlyList<string> CodesSentTo(string phone) => _codes.TryGetValue(phone, out var codes) ? codes : [];

    public string LastCodeSentTo(string phone) => CodesSentTo(phone)[^1];
}
