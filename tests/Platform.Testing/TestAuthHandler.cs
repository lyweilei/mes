using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.MultiTenancy;

namespace Platform.Testing;

/// <summary>
/// 测试专用认证：把测试请求头换成已认证主体的 <c>tenant_id</c> / <c>sub</c> 声明，
/// 之后与生产一样由令牌中间件从声明建立租户上下文。只注册在测试宿主中（<see cref="MesHostFactory{TEntryPoint}"/>）。
/// </summary>
/// <remarks>真实令牌的签发与校验由 Platform.Identity.IntegrationTests 覆盖（BE-006）；这里只关心以哪个租户 / 用户调用，用测试方案更快。</remarks>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string TenantHeader = "X-Test-Tenant-Id";
    public const string UserHeader = "X-Test-User-Id";

    /// <summary>可选：以运营账号身份调用（BE-402）。值为运营角色（<c>super_admin</c> / <c>operator</c>）；令牌里不带租户，与真实的运营令牌一致。</summary>
    public const string OpsRoleHeader = "X-Test-Ops-Role";

    /// <summary>可选：令牌多少秒后到期（写入认证属性的 <c>ExpiresUtc</c>，与 OpenIddict 校验端的行为一致）。</summary>
    public const string ExpiresInHeader = "X-Test-Auth-Expires-In";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers.TryGetValue(OpsRoleHeader, out var opsRole))
        {
            var operatorId = Request.Headers.TryGetValue(UserHeader, out var operatorHeader) ? operatorHeader.ToString() : Guid.CreateVersion7().ToString();
            var opsPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", operatorId), new Claim("ops_role", opsRole.ToString())], SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(opsPrincipal, new AuthenticationProperties(), SchemeName)));
        }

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
        var properties = new AuthenticationProperties();
        if (Request.Headers.TryGetValue(ExpiresInHeader, out var expiresIn) && double.TryParse(expiresIn.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var seconds))
        {
            properties.ExpiresUtc = TimeProvider.System.GetUtcNow().AddSeconds(seconds);
        }

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, properties, SchemeName)));
    }
}
