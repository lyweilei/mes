using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Platform.Identity.IntegrationTests;

/// <summary>登录接口的调用封装，按前端的方式发请求。</summary>
internal static class AuthApi
{
    private static int _phoneSequence = Random.Shared.Next(0, 1_000_000);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>每个用例用不同的手机号，互不影响限流。</summary>
    public static string NewPhone() => "139" + Interlocked.Increment(ref _phoneSequence).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

    public static async Task<HttpResponseMessage> SendCodeAsync(HttpClient client, string phone, string? deviceId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, IdentityEndpoints.SmsCodesRoute)
        {
            Content = JsonContent.Create(new { phone }),
        };
        if (deviceId is not null)
        {
            request.Headers.Add(IdentityEndpoints.DeviceIdHeader, deviceId);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string phone, string code) =>
        PostFormAsync(client, IdentityEndpoints.TokenRoute, new Dictionary<string, string>
        {
            ["grant_type"] = IdentityEndpoints.SmsCodeGrantType,
            ["phone"] = phone,
            ["code"] = code,
        });

    public static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        PostFormAsync(client, IdentityEndpoints.TokenRoute, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        });

    public static Task<HttpResponseMessage> RevokeAsync(HttpClient client, string token) =>
        PostFormAsync(client, IdentityEndpoints.RevocationRoute, new Dictionary<string, string>
        {
            ["token"] = token,
            ["token_type_hint"] = "refresh_token",
        });

    /// <summary>发码并登录成功，返回令牌。</summary>
    public static async Task<TokenResponse> SignInAsync(IdentityHostFixture fixture, HttpClient client, string phone)
    {
        using (var sent = await SendCodeAsync(client, phone))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var response = await LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ReadTokenAsync(response);
    }

    public static async Task<TokenResponse> ReadTokenAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        var root = document.RootElement;
        return new TokenResponse(
            root.GetProperty("access_token").GetString()!,
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
            root.GetProperty("expires_in").GetInt32(),
            root.GetProperty("token_type").GetString()!);
    }

    /// <summary>读取 ProblemDetails 的 code 与 args。</summary>
    public static async Task<Problem> ReadProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        var root = document.RootElement;
        return new Problem(
            (int)response.StatusCode,
            root.GetProperty("code").GetString()!,
            root.GetProperty("title").GetString()!,
            root.TryGetProperty("args", out var args) ? args.Clone() : null,
            root.TryGetProperty("errors", out var errors) ? errors.Clone() : null);
    }

    /// <summary>解出 JWT 负载（访问令牌签名不加密，ADR 0008）。</summary>
    public static JsonElement DecodePayload(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string route, Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(new Uri(route, UriKind.Relative), content, CancellationToken);
    }
}

internal sealed record TokenResponse(string AccessToken, string? RefreshToken, int ExpiresIn, string TokenType);

internal sealed record Problem(int Status, string Code, string Title, JsonElement? Args, JsonElement? Errors);
