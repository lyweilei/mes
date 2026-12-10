using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.MultiTenancy;

namespace TenantIsolation.Tests.Hosting;

/// <summary>
/// 测试专用认证：把测试请求头换成已认证主体的 <c>tenant_id</c> / <c>sub</c> 声明，
/// 之后与生产一样由 <see cref="TenantContextMiddleware"/> 从声明建立租户上下文。只注册在测试宿主中。
/// </summary>
/// <remarks>真实令牌的签发与校验由 Platform.Identity.IntegrationTests 覆盖（BE-006）；这里只关心「换租户访问拿不到」，用测试方案更快。</remarks>
internal sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string TenantHeader = "X-Test-Tenant-Id";
    public const string UserHeader = "X-Test-User-Id";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(TenantHeader, out var tenant))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new(TenantClaimTypes.TenantId, tenant.ToString()) };
        if (Request.Headers.TryGetValue(UserHeader, out var user))
        {
            claims.Add(new Claim(TenantClaimTypes.UserId, user.ToString()));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
