using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;

namespace Platform.Identity.IntegrationTests;

/// <summary>外壳布局用到的接口（FE-007）：当前登录用户、菜单树，都需要有效令牌。</summary>
public class CurrentUserTests(IdentityHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Me_WithToken_ReturnsOwnAccount()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);

        using var client = fixture.CreateClient(token.AccessToken);
        var me = await client.GetFromJsonAsync<CurrentUser>(IdentityEndpoints.CurrentUserRoute, CancellationToken);

        me.ShouldBe(new CurrentUser(account.UserId, account.TenantId, phone));
    }

    [Fact]
    public async Task Me_WhenTenantHasFactoryName_ReturnsIt()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);

        using var client = fixture.CreateClient(
            services => services.AddSingleton<Platform.Kernel.MultiTenancy.ITenantAccessPolicy>(new NamedFactoryPolicy("测试工厂")));
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.AccessToken);
        var me = await client.GetFromJsonAsync<CurrentUser>(IdentityEndpoints.CurrentUserRoute, CancellationToken);

        me.ShouldBe(new CurrentUser(account.UserId, account.TenantId, phone, "测试工厂"));
    }

    private sealed class NamedFactoryPolicy(string name) : Platform.Kernel.MultiTenancy.ITenantAccessPolicy
    {
        public Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<string?> FindFactoryNameAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult<string?>(name);
    }

    [Fact]
    public async Task Me_AfterAccountDisabled_ReturnsSessionExpired()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);
        await fixture.SetEnabledAsync(account.UserId, enabled: false);

        using var client = fixture.CreateClient(token.AccessToken);
        using var response = await client.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("auth.session.expired");
    }

    [Theory]
    [InlineData(IdentityEndpoints.CurrentUserRoute)]
    [InlineData("/api/kernel/menus")]
    public async Task WithoutToken_ReturnsUnauthorized(string route)
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync(new Uri(route, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Menus_WithToken_ReturnsTree()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);

        using var client = fixture.CreateClient(token.AccessToken);
        var menus = await client.GetFromJsonAsync<List<MenuNode>>("/api/kernel/menus", CancellationToken);

        menus.ShouldNotBeNull();
    }
}
