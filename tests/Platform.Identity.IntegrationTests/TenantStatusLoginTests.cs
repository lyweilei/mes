using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Kernel.Data;

namespace Platform.Identity.IntegrationTests;

/// <summary>租户停用对登录的影响（BE-404，PRD F-O07）：停用后所有用户无法登录、已登录的会话立即失效；重新开启后可再次登录，数据不变。</summary>
public class TenantStatusLoginTests(IdentityHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string FactoryCodeOf(Guid tenantId) => ("F" + tenantId.ToString("N")[..12]).ToUpperInvariant();

    /// <summary>在平台层写入一条已开通的租户记录，并为其登记两个用户账号。</summary>
    private async Task<(Guid TenantId, string PhoneA, string PhoneB)> CreateTenantWithUsersAsync()
    {
        var tenantId = Guid.CreateVersion7();
        var phoneA = AuthApi.NewPhone();
        var phoneB = AuthApi.NewPhone();
        var now = fixture.Time.GetUtcNow();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            string[] modules = ["basedata"];
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO platform.tenant (id, name, factory_code, factory_name, admin_phone, kind, user_limit, modules, valid_from, valid_until, status, provision_status, created_at, updated_at)
                VALUES ({tenantId}, {"停用测试工厂"}, {FactoryCodeOf(tenantId)}, {"停用测试工厂"}, {phoneA}, {"formal"}, {10}, {modules}, {now}, {now.AddYears(1)}, {"active"}, {"succeeded"}, {now}, {now})
                """,
                CancellationToken);

            var registry = scope.ServiceProvider.GetRequiredService<Platform.Kernel.Accounts.ITenantUserAccountRegistry>();
            (await registry.RegisterAsync(tenantId, Guid.CreateVersion7(), phoneA, CancellationToken)).IsSuccess.ShouldBeTrue();
            (await registry.RegisterAsync(tenantId, Guid.CreateVersion7(), phoneB, CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        return (tenantId, phoneA, phoneB);
    }

    private async Task<HttpClient> OperatorClientAsync()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone);
        using var anonymous = fixture.CreateClient();
        using (var sent = await anonymous.PostAsJsonAsync(new Uri(OperatorEndpoints.SmsCodesRoute, UriKind.Relative), new { phone }, CancellationToken))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = OperatorEndpoints.SmsCodeGrantType,
            ["phone"] = phone,
            ["code"] = fixture.Sms.LastCodeSentTo(phone),
        });
        using var login = await anonymous.PostAsync(new Uri(OperatorEndpoints.TokenRoute, UriKind.Relative), content, CancellationToken);
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync(CancellationToken));
        return fixture.CreateClient((await AuthApi.ReadTokenAsync(login)).AccessToken);
    }

    [Fact]
    public async Task DisableTenant_RevokesAllSessions_AndBlocksLoginAndRefresh_UntilEnabledAgain()
    {
        var (tenantId, phoneA, phoneB) = await CreateTenantWithUsersAsync();
        using var anonymous = fixture.CreateClient();
        var tokenA = await AuthApi.SignInAsync(fixture, anonymous, phoneA);
        var tokenB = await AuthApi.SignInAsync(fixture, anonymous, phoneB);
        using (var me = fixture.CreateClient(tokenA.AccessToken))
        {
            (await me.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var ops = await OperatorClientAsync();
        using var disabled = await ops.PostAsync(new Uri($"/ops-api/tenants/{tenantId}/disable", UriKind.Relative), content: null, CancellationToken);
        disabled.StatusCode.ShouldBe(HttpStatusCode.OK, await disabled.Content.ReadAsStringAsync(CancellationToken));

        // 已登录的会话立即失效：访问令牌被拒，刷新令牌不能续期
        foreach (var token in new[] { tokenA, tokenB })
        {
            using var stale = fixture.CreateClient(token.AccessToken);
            (await stale.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var refresh = await AuthApi.RefreshAsync(anonymous, token.RefreshToken!);
            refresh.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        }

        // 无法再登录：不发验证码，也不暴露「租户已停用」，与账号停用同一个错误
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var sentBefore = fixture.Sms.CodesSentTo(phoneA).Count;
        using (var send = await AuthApi.SendCodeAsync(anonymous, phoneA))
        {
            send.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await AuthApi.ReadProblemAsync(send)).Code.ShouldBe("auth.login.unavailable");
        }

        fixture.Sms.CodesSentTo(phoneA).Count.ShouldBe(sentBefore);

        // 重新开启：账号与数据原样，重新登录即可
        using var enabled = await ops.PostAsync(new Uri($"/ops-api/tenants/{tenantId}/enable", UriKind.Relative), content: null, CancellationToken);
        enabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var again = await AuthApi.SignInAsync(fixture, anonymous, phoneA);
        using var client = fixture.CreateClient(again.AccessToken);
        (await client.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SamePhoneInTwoTenants_RequiresFactoryCode_AndCodeIsNotConsumedByTheFirstAttempt()
    {
        var (tenantA, phone, _) = await CreateTenantWithUsersAsync();
        var (tenantB, _, _) = await CreateTenantWithUsersAsync();
        var userInB = Guid.CreateVersion7();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<Platform.Kernel.Accounts.ITenantUserAccountRegistry>();
            (await registry.RegisterAsync(tenantB, userInB, phone, CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        using var anonymous = fixture.CreateClient();
        using (var send = await AuthApi.SendCodeAsync(anonymous, phone))
        {
            send.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var code = fixture.Sms.LastCodeSentTo(phone);
        using (var ambiguous = await AuthApi.LoginAsync(anonymous, phone, code))
        {
            ambiguous.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await AuthApi.ReadProblemAsync(ambiguous)).Code.ShouldBe("auth.login.factory_required");
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = IdentityEndpoints.SmsCodeGrantType,
            ["phone"] = phone,
            ["code"] = code,
            ["factory_code"] = FactoryCodeOf(tenantB).ToLowerInvariant(),
        });
        using var login = await anonymous.PostAsync(new Uri(IdentityEndpoints.TokenRoute, UriKind.Relative), content, CancellationToken);
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync(CancellationToken));
        var token = await AuthApi.ReadTokenAsync(login);
        using var client = fixture.CreateClient(token.AccessToken);
        var me = await client.GetFromJsonAsync<CurrentUser>(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken);
        me!.TenantId.ShouldBe(tenantB);
        me.UserId.ShouldBe(userInB);
        tenantA.ShouldNotBe(tenantB);
    }

    [Fact]
    public async Task WechatScan_OpenIdInTwoTenants_ReturnsTicket_ThenFactoryCodeContinuesWithoutRescan()
    {
        var (tenantA, phone, _) = await CreateTenantWithUsersAsync();
        var (tenantB, _, _) = await CreateTenantWithUsersAsync();
        var userInB = Guid.CreateVersion7();
        var openId = "o-multi-" + Guid.CreateVersion7().ToString("N");
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<Platform.Kernel.Accounts.ITenantUserAccountRegistry>();
            (await registry.RegisterAsync(tenantB, userInB, phone, CancellationToken)).IsSuccess.ShouldBeTrue();
            var db = scope.ServiceProvider.GetRequiredService<Platform.Kernel.Data.SystemDbContext>();
            foreach (var account in db.Set<TenantUserAccount>().Where(item => item.Phone == phone))
            {
                account.WechatOpenId = openId;
            }

            await db.SaveChangesAsync(CancellationToken);
        }

        fixture.Wechat.Map("scan-multi", openId);
        using var anonymous = fixture.CreateClient();
        var info = await anonymous.GetFromJsonAsync<System.Text.Json.JsonElement>(new Uri(IdentityEndpoints.WechatAuthorizeRoute, UriKind.Relative), CancellationToken);
        using var scan = await anonymous.PostAsync(
            new Uri(IdentityEndpoints.TokenRoute, UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = IdentityEndpoints.WechatCodeGrantType,
                ["code"] = "scan-multi",
                ["state"] = info.GetProperty("state").GetString()!,
            }),
            CancellationToken);
        var problem = await AuthApi.ReadProblemAsync(scan);
        problem.Code.ShouldBe("auth.login.factory_required");
        var ticket = problem.Args!.Value.GetProperty("bindTicket").GetString()!;

        // 不重新扫码（微信 code 已用掉），凭据 + 工厂代码即可登录
        using var proceed = await anonymous.PostAsync(
            new Uri(IdentityEndpoints.TokenRoute, UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = IdentityEndpoints.WechatCodeGrantType,
                ["bind_ticket"] = ticket,
                ["factory_code"] = FactoryCodeOf(tenantB),
            }),
            CancellationToken);
        proceed.StatusCode.ShouldBe(HttpStatusCode.OK, await proceed.Content.ReadAsStringAsync(CancellationToken));
        AuthApi.DecodePayload((await AuthApi.ReadTokenAsync(proceed)).AccessToken).GetProperty("tenant_id").GetString().ShouldBe(tenantB.ToString());
        tenantA.ShouldNotBe(tenantB);
    }

    [Fact]
    public async Task CodeIssuedBeforeDisable_CannotLogIn_AfterTenantDisabled()
    {
        var (tenantId, phoneA, _) = await CreateTenantWithUsersAsync();
        using var anonymous = fixture.CreateClient();
        using (var sent = await AuthApi.SendCodeAsync(anonymous, phoneA))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var ops = await OperatorClientAsync();
        (await ops.PostAsync(new Uri($"/ops-api/tenants/{tenantId}/disable", UriKind.Relative), content: null, CancellationToken)).EnsureSuccessStatusCode();

        using var login = await AuthApi.LoginAsync(anonymous, phoneA, fixture.Sms.LastCodeSentTo(phoneA));

        login.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(login)).Code.ShouldBe("auth.login.unavailable");
    }

    [Fact]
    public async Task TenantWithUnfinishedProvisioning_CannotLogIn()
    {
        var (tenantId, phoneA, _) = await CreateTenantWithUsersAsync();
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SystemDbContext>().Database
                .ExecuteSqlAsync($"UPDATE platform.tenant SET provision_status = {"failed"} WHERE id = {tenantId}", CancellationToken);
        }

        using var anonymous = fixture.CreateClient();
        using var send = await AuthApi.SendCodeAsync(anonymous, phoneA);

        send.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(send)).Code.ShouldBe("auth.login.unavailable");
    }

    [Fact]
    public async Task AccountsOfTenantsWithoutRecord_StillLogIn()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();

        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);

        token.AccessToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task TenantDisabledBetweenCheckAndSessionStart_NewSessionIsRevoked_AndLoginFails()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        var policy = new FlipAfterPolicy(usableCalls: 2); // 发码、验证码校验两次通过，开会话后的复核不通过
        using var client = fixture.CreateClient(services => services.AddSingleton<Platform.Kernel.MultiTenancy.ITenantAccessPolicy>(policy));
        using (var sent = await AuthApi.SendCodeAsync(client, phone))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var login = await AuthApi.LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));

        login.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(login)).Code.ShouldBe("auth.login.unavailable");
        await using var scope = fixture.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<SystemDbContext>().Set<TenantUserAccount>().SingleAsync(item => item.Phone == phone, CancellationToken);
        var authorizations = scope.ServiceProvider.GetRequiredService<OpenIddict.Abstractions.IOpenIddictAuthorizationManager>();
        await foreach (var authorization in authorizations.FindBySubjectAsync(account.UserId.ToString(), CancellationToken))
        {
            (await authorizations.GetStatusAsync(authorization, CancellationToken)).ShouldNotBe(OpenIddict.Abstractions.OpenIddictConstants.Statuses.Valid, "刚开的会话已被撤销");
        }
    }

    private sealed class FlipAfterPolicy(int usableCalls) : Platform.Kernel.MultiTenancy.ITenantAccessPolicy
    {
        private int _calls;

        public Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult(Interlocked.Increment(ref _calls) <= usableCalls);
    }
}
