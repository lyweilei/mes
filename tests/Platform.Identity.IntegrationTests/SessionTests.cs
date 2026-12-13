using System.Net;
using Npgsql;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace Platform.Identity.IntegrationTests;

/// <summary>会话（PRD F-A05）：访问令牌 15 分钟、刷新续期、会话固定 7 天不随续期延长、停用即失效、退出登录吊销。</summary>
public class SessionTests(IdentityHostFixture fixture)
{
    [Fact]
    public async Task Refresh_IssuesNewTokensForSameTenantAndUser()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, client, phone);

        fixture.Time.Advance(TimeSpan.FromMinutes(10));
        using var response = await AuthApi.RefreshAsync(client, login.RefreshToken!);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshed = await AuthApi.ReadTokenAsync(response);
        refreshed.AccessToken.ShouldNotBe(login.AccessToken);
        refreshed.RefreshToken.ShouldNotBeNullOrEmpty();
        var claims = AuthApi.DecodePayload(refreshed.AccessToken);
        claims.GetProperty(TenantClaimTypes.TenantId).GetString().ShouldBe(account.TenantId.ToString());
        claims.GetProperty(TenantClaimTypes.UserId).GetString().ShouldBe(account.UserId.ToString());
    }

    [Fact]
    public async Task Refresh_DoesNotExtendSessionBeyondSevenDaysFromLogin()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, client, phone);
        var loginAt = fixture.Time.GetUtcNow();

        fixture.Time.Advance(TimeSpan.FromDays(1));
        using var response = await AuthApi.RefreshAsync(client, login.RefreshToken!);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var expirations = await RefreshTokenExpirationsAsync(account.UserId);
        expirations.Count.ShouldBe(2);
        foreach (var expiration in expirations)
        {
            (expiration - loginAt).ShouldBe(TimeSpan.FromDays(7), TimeSpan.FromSeconds(2));
        }
    }

    [Fact]
    public async Task Refresh_AfterAccountDisabled_IsRejected_BecauseSessionIsRevoked()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, client, phone);

        await fixture.SetEnabledAsync(account.UserId, enabled: false);
        using var response = await AuthApi.RefreshAsync(client, login.RefreshToken!);

        // 停用账号会吊销其全部会话（BE-105），刷新令牌随之失效，由 OpenIddict 以协议错误应答；前端把任何续期失败都当作回到登录页
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("invalid_grant");
    }

    [Fact]
    public async Task Revoke_InvalidatesRefreshToken()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, client, phone);

        using (var revoked = await AuthApi.RevokeAsync(client, login.RefreshToken!))
        {
            revoked.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var response = await AuthApi.RefreshAsync(client, login.RefreshToken!);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("invalid_grant");
    }

    [Fact]
    public async Task ExpiredAccessToken_DoesNotEstablishTenantContext()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, anonymous, phone);

        fixture.Time.Advance(TimeSpan.FromMinutes(16));
        using var client = fixture.CreateClient(login.AccessToken);
        var whoAmI = await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<WhoAmI>(
            client, IdentityHostFixture.WhoAmIPath, TestContext.Current.CancellationToken);

        whoAmI.ShouldBe(new WhoAmI(null, null));
    }

    [Fact]
    public async Task AccessToken_AuthenticationExpiry_IsPassedToTheAuthenticationProperties()
    {
        // SignalR 的 CloseOnAuthenticationExpiration 读取的就是这里的 ExpiresUtc：必须等于令牌有效期，否则长连接不会随令牌过期断开
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var login = await AuthApi.SignInAsync(fixture, anonymous, phone);
        var issuedAt = fixture.Time.GetUtcNow();

        using var client = fixture.CreateClient(login.AccessToken);
        var expiry = await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<AuthExpiry>(
            client, IdentityHostFixture.AuthExpiryPath, TestContext.Current.CancellationToken);

        expiry.ShouldNotBeNull().Succeeded.ShouldBeTrue();
        var expiresUtc = expiry.ExpiresUtc.ShouldNotBeNull();
        expiresUtc.ShouldBe(issuedAt.AddSeconds(login.ExpiresIn), tolerance: TimeSpan.FromSeconds(5));
    }

    private async Task<List<DateTimeOffset>> RefreshTokenExpirationsAsync(Guid userId)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.PlatformConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT expiration_date FROM platform.oidc_token WHERE subject = @subject AND type = 'urn:ietf:params:oauth:token-type:refresh_token' ORDER BY creation_date",
            connection);
        command.Parameters.AddWithValue("subject", userId.ToString());
        var result = new List<DateTimeOffset>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            result.Add(new DateTimeOffset(reader.GetDateTime(0), TimeSpan.Zero));
        }

        return result;
    }
}
