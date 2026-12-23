using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.Identity.Wechat;

/// <summary>微信用授权码换得的身份。<paramref name="OpenId"/> 对应开放平台网站应用（同一人在不同应用下 openid 不同）。</summary>
internal sealed record WechatIdentity(string OpenId, string? UnionId);

/// <summary>调微信开放平台换取 openid（扩展点：测试替换为假实现）。授权码被拒绝或网络失败返回 <see langword="null"/>。</summary>
internal interface IWechatOAuthClient
{
    Task<WechatIdentity?> ExchangeCodeAsync(string code, CancellationToken cancellationToken);
}

internal sealed partial class WechatOAuthClient(HttpClient http, IOptionsMonitor<PlatformIdentityOptions> options, ILogger<WechatOAuthClient> logger) : IWechatOAuthClient
{
    public async Task<WechatIdentity?> ExchangeCodeAsync(string code, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue.WeChat;
        var url = $"https://api.weixin.qq.com/sns/oauth2/access_token?appid={Uri.EscapeDataString(settings.AppId ?? string.Empty)}"
            + $"&secret={Uri.EscapeDataString(settings.AppSecret ?? string.Empty)}&code={Uri.EscapeDataString(code)}&grant_type=authorization_code";
        try
        {
            using var response = await http.GetAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            if (root.TryGetProperty("openid", out var openId) && openId.GetString() is { Length: > 0 } id)
            {
                return new WechatIdentity(id, root.TryGetProperty("unionid", out var unionId) ? unionId.GetString() : null);
            }

            LogRejected(logger, root.TryGetProperty("errcode", out var errCode) ? errCode.ToString() : "unknown");
            return null;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            LogFailed(logger, exception);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "微信拒绝了授权码，errcode={ErrCode}")]
    private static partial void LogRejected(ILogger logger, string errCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "调用微信开放平台失败")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
