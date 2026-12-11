using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Platform.Kernel.MultiTenancy;

[assembly: AssemblyFixture(typeof(Platform.Gateway.IntegrationTests.DownstreamStub))]

namespace Platform.Gateway.IntegrationTests;

/// <summary>下游请求的记录。</summary>
public sealed record ForwardedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// 下游桩：本机随机端口上的 Kestrel，扮演宿主——公布 OIDC 元数据与签名公钥（网关据此校验令牌），
/// 并记录收到的每个 <c>/api/**</c>、<c>/ops-api/**</c> 请求。
/// </summary>
public sealed class DownstreamStub : IAsyncLifetime
{
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly ConcurrentQueue<ForwardedRequest> _requests = new();
    private WebApplication? _app;

    public DownstreamStub()
    {
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = "gateway-tests" };
    }

    /// <summary>桩的根地址，同时是令牌签发方（以 / 结尾）。</summary>
    public Uri BaseAddress { get; private set; } = null!;

    public RsaSecurityKey SigningKey { get; }

    public IEnumerable<ForwardedRequest> Requests => _requests;

    /// <summary>桩收到的、路径为 <paramref name="path"/> 的请求。</summary>
    public ForwardedRequest? Find(string path) => _requests.LastOrDefault(request => string.Equals(request.Path, path, StringComparison.Ordinal));

    /// <summary>签发与宿主同形的访问令牌（签名 JWT，<c>typ = at+jwt</c>，含 <c>sub</c> 与 <c>tenant_id</c>）。</summary>
    public string IssueAccessToken(
        Guid tenantId,
        Guid userId,
        TimeSpan? lifetime = null,
        string? issuer = null,
        SecurityKey? signingKey = null)
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(15));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? BaseAddress.AbsoluteUri,
            Subject = new ClaimsIdentity(
            [
                new Claim(TenantClaimTypes.UserId, userId.ToString()),
                new Claim(TenantClaimTypes.TenantId, tenantId.ToString()),
            ]),
            IssuedAt = expires < now ? expires.AddMinutes(-15) : now,
            NotBefore = expires < now ? expires.AddMinutes(-15) : now,
            Expires = expires,
            TokenType = "at+jwt",
            SigningCredentials = new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();

        _app.MapGet("/.well-known/openid-configuration", () => Results.Json(new Dictionary<string, object>
        {
            ["issuer"] = BaseAddress.AbsoluteUri,
            ["jwks_uri"] = new Uri(BaseAddress, ".well-known/jwks").AbsoluteUri,
        }));
        _app.MapGet("/.well-known/jwks", () =>
        {
            var parameters = _rsa.ExportParameters(includePrivateParameters: false);
            return Results.Json(new Dictionary<string, object>
            {
                ["keys"] = new[]
                {
                    new Dictionary<string, string>
                    {
                        ["kty"] = "RSA",
                        ["use"] = "sig",
                        ["alg"] = SecurityAlgorithms.RsaSha256,
                        ["kid"] = SigningKey.KeyId,
                        ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
                        ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            });
        });
        _app.Map("/api/{**path}", (Delegate)Record);
        _app.Map("/ops-api/{**path}", (Delegate)Record);

        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseAddress = new Uri(address.TrimEnd('/') + "/");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        _rsa.Dispose();
    }

    private async Task<IResult> Record(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        var headers = context.Request.Headers.ToDictionary(
            header => header.Key,
            header => header.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);
        _requests.Enqueue(new ForwardedRequest(context.Request.Method, context.Request.Path.Value ?? string.Empty, headers, body));
        return Results.Ok(new { forwarded = true });
    }
}
