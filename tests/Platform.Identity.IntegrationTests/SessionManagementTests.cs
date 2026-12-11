using System.Net;
using System.Net.Http.Json;

namespace Platform.Identity.IntegrationTests;

/// <summary>会话管理（BE-105，PRD F-A05）：查看本人各设备的会话、下线其他会话立即失效、停用用户全部会话失效。</summary>
public class SessionManagementTests(IdentityHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static Uri Route(string path = "") => new(IdentityEndpoints.SessionsRoute + path, UriKind.Relative);

    /// <summary>同一账号在两个设备上各登录一次（验证码有效期内间隔 60 秒以上）。</summary>
    private async Task<(Guid UserId, TokenResponse Phone, TokenResponse Pc)> TwoLoginsAsync()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var first = await AuthApi.SignInAsync(fixture, anonymous, phone);
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var second = await AuthApi.SignInAsync(fixture, anonymous, phone);
        return (account.UserId, first, second);
    }

    private static async Task<List<SessionDto>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<SessionDto>>(Route(), CancellationToken))!;

    [Fact]
    public async Task List_ShowsEachLogin_AndMarksTheCurrentOne()
    {
        var (_, first, second) = await TwoLoginsAsync();

        using var client = fixture.CreateClient(second.AccessToken);
        var sessions = await ListAsync(client);

        sessions.Count.ShouldBe(2);
        sessions.Count(session => session.IsCurrent).ShouldBe(1);
        sessions.Single(session => session.IsCurrent).ExpiresAt.ShouldBeGreaterThan(sessions.Single(session => session.IsCurrent).CreatedAt);
        using var other = fixture.CreateClient(first.AccessToken);
        (await ListAsync(other)).Single(session => session.IsCurrent).Id.ShouldNotBe(sessions.Single(session => session.IsCurrent).Id);
    }

    [Fact]
    public async Task Refresh_KeepsTheSameSession()
    {
        var (_, first, second) = await TwoLoginsAsync();
        using var anonymous = fixture.CreateClient();
        using var refreshed = await AuthApi.RefreshAsync(anonymous, second.RefreshToken!);
        var renewed = await AuthApi.ReadTokenAsync(refreshed);

        using var client = fixture.CreateClient(renewed.AccessToken);
        var sessions = await ListAsync(client);

        sessions.Count.ShouldBe(2);
        using var before = fixture.CreateClient(second.AccessToken);
        (await ListAsync(before)).Single(session => session.IsCurrent).Id.ShouldBe(sessions.Single(session => session.IsCurrent).Id);
        first.AccessToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task RevokeOtherSession_InvalidatesItsTokensImmediately_AndKeepsTheCurrent()
    {
        var (_, first, second) = await TwoLoginsAsync();
        using var current = fixture.CreateClient(second.AccessToken);
        var target = (await ListAsync(current)).Single(session => !session.IsCurrent);

        using var revoked = await current.DeleteAsync(Route($"/{target.Id}"), CancellationToken);

        revoked.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var stale = fixture.CreateClient(first.AccessToken);
        using var denied = await stale.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var anonymous = fixture.CreateClient();
        using var refresh = await AuthApi.RefreshAsync(anonymous, first.RefreshToken!);
        refresh.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        (await ListAsync(current)).ShouldHaveSingleItem().IsCurrent.ShouldBeTrue();
        using var me = await current.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken);
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RevokeCurrentSession_IsRejected()
    {
        var (_, _, second) = await TwoLoginsAsync();
        using var client = fixture.CreateClient(second.AccessToken);
        var self = (await ListAsync(client)).Single(session => session.IsCurrent);

        using var response = await client.DeleteAsync(Route($"/{self.Id}"), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("auth.session.current");
    }

    [Fact]
    public async Task RevokeOthers_SignsOutEveryOtherSession()
    {
        var (_, first, second) = await TwoLoginsAsync();
        using var current = fixture.CreateClient(second.AccessToken);

        using var response = await current.DeleteAsync(Route(), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<RevokedDto>(CancellationToken))!.Count.ShouldBe(1);
        using var stale = fixture.CreateClient(first.AccessToken);
        (await stale.GetAsync(Route(), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ListAsync(current)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AnotherUsersSession_IsNotFound_AndStaysValid()
    {
        var (_, victim, _) = await TwoLoginsAsync();
        using var victimClient = fixture.CreateClient(victim.AccessToken);
        var victimSession = (await ListAsync(victimClient)).Single(session => session.IsCurrent);
        var attackerPhone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(attackerPhone);
        using var anonymous = fixture.CreateClient();
        var attacker = await AuthApi.SignInAsync(fixture, anonymous, attackerPhone);

        using var client = fixture.CreateClient(attacker.AccessToken);
        using var response = await client.DeleteAsync(Route($"/{victimSession.Id}"), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ListAsync(client)).ShouldHaveSingleItem();
        (await victimClient.GetAsync(Route(), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DisablingTheUser_InvalidatesAllSessionsAtOnce()
    {
        var (userId, first, second) = await TwoLoginsAsync();

        await fixture.SetEnabledAsync(userId, enabled: false);

        foreach (var token in new[] { first, second })
        {
            using var client = fixture.CreateClient(token.AccessToken);
            (await client.GetAsync(Route(), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var anonymous = fixture.CreateClient();
            (await AuthApi.RefreshAsync(anonymous, token.RefreshToken!)).StatusCode.ShouldNotBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Sessions_RequireAToken()
    {
        using var client = fixture.CreateClient();

        (await client.GetAsync(Route(), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.DeleteAsync(Route(), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private sealed record SessionDto(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset LastActiveAt, DateTimeOffset ExpiresAt, bool IsCurrent);

    private sealed record RevokedDto(int Count);
}
