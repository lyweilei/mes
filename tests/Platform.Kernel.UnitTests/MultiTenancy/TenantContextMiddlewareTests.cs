using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.UnitTests.MultiTenancy;

public class TenantContextMiddlewareTests
{
    private static readonly Guid _tenantId = Guid.CreateVersion7();
    private static readonly Guid _userId = Guid.CreateVersion7();

    [Fact]
    public async Task Invoke_WithAuthenticatedTenantClaims_InitializesContext()
    {
        var tenant = await InvokeAsync(Authenticated(
            new Claim(TenantClaimTypes.TenantId, _tenantId.ToString()),
            new Claim(TenantClaimTypes.UserId, _userId.ToString())));

        tenant.TenantId.ShouldBe(_tenantId);
        tenant.UserId.ShouldBe(_userId);
    }

    [Fact]
    public async Task Invoke_WithUnauthenticatedPrincipal_IgnoresClaims()
    {
        // 未经认证的主体（例如伪造但未通过校验的令牌）中的声明一律不信
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(TenantClaimTypes.TenantId, _tenantId.ToString())]));

        var tenant = await InvokeAsync(principal);

        tenant.TenantId.ShouldBeNull();
    }

    [Fact]
    public async Task Invoke_WithTenantHeaderOrQuery_IgnoresThem()
    {
        var tenant = await InvokeAsync(new ClaimsPrincipal(), context =>
        {
            context.Request.Headers["X-Tenant-Id"] = _tenantId.ToString();
            context.Request.QueryString = new QueryString($"?tenant_id={_tenantId}");
        });

        tenant.TenantId.ShouldBeNull();
    }

    [Fact]
    public async Task Invoke_WithMalformedTenantClaim_LeavesContextUnresolved()
    {
        var tenant = await InvokeAsync(Authenticated(new Claim(TenantClaimTypes.TenantId, "not-a-guid")));

        tenant.TenantId.ShouldBeNull();
    }

    [Fact]
    public async Task Invoke_WithoutTenantClaim_LeavesContextUnresolved()
    {
        // 平台运营账号的令牌不含租户声明
        var tenant = await InvokeAsync(Authenticated(new Claim(TenantClaimTypes.UserId, _userId.ToString())));

        tenant.TenantId.ShouldBeNull();
    }

    [Fact]
    public async Task Invoke_AlwaysCallsNext()
    {
        var called = false;
        var middleware = new TenantContextMiddleware(_ => { called = true; return Task.CompletedTask; }, NullLogger<TenantContextMiddleware>.Instance);

        await middleware.InvokeAsync(new DefaultHttpContext(), new TenantContext());

        called.ShouldBeTrue();
    }

    private static ClaimsPrincipal Authenticated(params Claim[] claims) => new(new ClaimsIdentity(claims, authenticationType: "test"));

    private static async Task<TenantContext> InvokeAsync(ClaimsPrincipal principal, Action<HttpContext>? arrange = null)
    {
        var tenant = new TenantContext();
        var httpContext = new DefaultHttpContext { User = principal };
        arrange?.Invoke(httpContext);
        var middleware = new TenantContextMiddleware(_ => Task.CompletedTask, NullLogger<TenantContextMiddleware>.Instance);

        await middleware.InvokeAsync(httpContext, tenant);

        return tenant;
    }
}
