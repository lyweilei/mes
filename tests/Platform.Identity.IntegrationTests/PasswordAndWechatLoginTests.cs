using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Accounts;

namespace Platform.Identity.IntegrationTests;

/// <summary>手机号 + 密码、微信扫码两种登录方式（与验证码登录并存）。</summary>
public class PasswordAndWechatLoginTests(IdentityHostFixture fixture)
{
    private const string Password = "Passw0rd-1";
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private async Task<(Guid TenantId, Guid UserId)> RegisterUserAsync(string phone, Guid? tenantId = null)
    {
        var tenant = tenantId ?? Guid.CreateVersion7();
        var user = Guid.CreateVersion7();
        await using var scope = fixture.Services.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<ITenantUserAccountRegistry>();
        (await registry.RegisterAsync(tenant, user, phone, CancellationToken)).IsSuccess.ShouldBeTrue();
        return (tenant, user);
    }

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient client, string route, Dictionary<string, string> form) =>
        client.PostAsync(new Uri(route, UriKind.Relative), new FormUrlEncodedContent(form), CancellationToken);

    private static Task<HttpResponseMessage> PasswordLoginAsync(HttpClient client, string phone, string password) =>
        PostFormAsync(client, IdentityEndpoints.TokenRoute, new() { ["grant_type"] = IdentityEndpoints.PasswordGrantType, ["phone"] = phone, ["password"] = password });

    /// <summary>验证码登录后给账号设好密码，返回匿名客户端。</summary>
    private async Task<HttpClient> UserWithPasswordAsync(string phone)
    {
        await RegisterUserAsync(phone);
        var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);
        using var authed = fixture.CreateClient(token.AccessToken);
        using var set = await authed.PutAsJsonAsync(new Uri(IdentityEndpoints.PasswordRoute, UriKind.Relative), new { newPassword = Password }, CancellationToken);
        set.StatusCode.ShouldBe(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync(CancellationToken));
        return anonymous;
    }

    [Fact]
    public async Task PasswordLogin_AfterSettingPassword_Succeeds_AndWrongPasswordIsRejected()
    {
        var phone = AuthApi.NewPhone();
        using var anonymous = await UserWithPasswordAsync(phone);

        using var ok = await PasswordLoginAsync(anonymous, phone, Password);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));

        using var wrong = await PasswordLoginAsync(anonymous, phone, "Wrong-pass-9");
        wrong.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(wrong)).Code.ShouldBe("auth.password.invalid");

        // 不存在的账号与密码错误同一个错误码
        using var unknown = await PasswordLoginAsync(anonymous, AuthApi.NewPhone(), Password);
        (await AuthApi.ReadProblemAsync(unknown)).Code.ShouldBe("auth.password.invalid");
    }

    [Fact]
    public async Task PasswordLogin_ConcurrentFailures_StillTripTheLockout()
    {
        var phone = AuthApi.NewPhone();
        using var anonymous = await UserWithPasswordAsync(phone);

        // 5 个并发的错误请求：计数必须原子累加，不能因读到同一个旧值而丢失
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PasswordLoginAsync(anonymous, phone, "Wrong-pass-9")));
        foreach (var response in responses)
        {
            response.Dispose();
        }

        using var locked = await PasswordLoginAsync(anonymous, phone, Password);
        (await AuthApi.ReadProblemAsync(locked)).Code.ShouldBe("auth.password.locked");
    }

    [Fact]
    public async Task PasswordLogin_WithoutPasswordSet_IsRejected()
    {
        var phone = AuthApi.NewPhone();
        await RegisterUserAsync(phone);
        using var anonymous = fixture.CreateClient();

        using var response = await PasswordLoginAsync(anonymous, phone, Password);

        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("auth.password.invalid");
    }

    [Fact]
    public async Task PasswordLogin_RepeatedFailures_LockAccount_UntilLockExpires()
    {
        var phone = AuthApi.NewPhone();
        using var anonymous = await UserWithPasswordAsync(phone);

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await PasswordLoginAsync(anonymous, phone, "Wrong-pass-9");
            (await AuthApi.ReadProblemAsync(wrong)).Code.ShouldBe("auth.password.invalid");
        }

        using var locked = await PasswordLoginAsync(anonymous, phone, Password);
        (await AuthApi.ReadProblemAsync(locked)).Code.ShouldBe("auth.password.locked");

        // 锁定只针对密码登录，验证码登录不受影响
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        (await AuthApi.SignInAsync(fixture, anonymous, phone)).AccessToken.ShouldNotBeNullOrEmpty();

        fixture.Time.Advance(TimeSpan.FromMinutes(16));
        using var unlocked = await PasswordLoginAsync(anonymous, phone, Password);
        unlocked.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SetPassword_RejectsWeakPassword_AndRequiresCurrentPasswordOnceSet()
    {
        var phone = AuthApi.NewPhone();
        await RegisterUserAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);
        using var authed = fixture.CreateClient(token.AccessToken);
        var route = new Uri(IdentityEndpoints.PasswordRoute, UriKind.Relative);

        using var weak = await authed.PutAsJsonAsync(route, new { newPassword = "12345678" }, CancellationToken);
        weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await authed.PutAsJsonAsync(route, new { newPassword = Password }, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var noCurrent = await authed.PutAsJsonAsync(route, new { newPassword = "Another-pass-2" }, CancellationToken);
        (await AuthApi.ReadProblemAsync(noCurrent)).Code.ShouldBe("auth.password.invalid");

        (await authed.PutAsJsonAsync(route, new { currentPassword = Password, newPassword = "Another-pass-2" }, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await PasswordLoginAsync(anonymous, phone, "Another-pass-2")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ResetPassword_WithSmsCode_SetsNewPassword_AndSignsOutExistingSessions()
    {
        var phone = AuthApi.NewPhone();
        using var anonymous = await UserWithPasswordAsync(phone);
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var session = await AuthApi.SignInAsync(fixture, anonymous, phone);

        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        (await AuthApi.SendCodeAsync(anonymous, phone)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = new { phone, code = fixture.Sms.LastCodeSentTo(phone), newPassword = "Reset-pass-3" };
        using var reset = await anonymous.PostAsJsonAsync(new Uri(IdentityEndpoints.PasswordResetRoute, UriKind.Relative), body, CancellationToken);
        reset.StatusCode.ShouldBe(HttpStatusCode.NoContent, await reset.Content.ReadAsStringAsync(CancellationToken));

        (await PasswordLoginAsync(anonymous, phone, "Reset-pass-3")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PasswordLoginAsync(anonymous, phone, Password)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        using var stale = fixture.CreateClient(session.AccessToken);
        (await stale.GetAsync(new Uri(IdentityEndpoints.CurrentUserRoute, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WechatLogin_AuthorizeIssuesState_ThenBindWithSmsCode_ThenScanLogsIn()
    {
        var phone = AuthApi.NewPhone();
        var (tenantId, userId) = await RegisterUserAsync(phone);
        using var anonymous = fixture.CreateClient();
        var openId = "o-" + Guid.CreateVersion7().ToString("N");
        fixture.Wechat.Map("scan-1", openId);
        fixture.Wechat.Map("scan-2", openId);

        var info = await anonymous.GetFromJsonAsync<JsonElement>(new Uri(IdentityEndpoints.WechatAuthorizeRoute, UriKind.Relative), CancellationToken);
        info.GetProperty("appId").GetString().ShouldBe("wx-test-app");
        var state = info.GetProperty("state").GetString()!;

        // 未绑定：返回绑定凭据
        using var first = await PostFormAsync(anonymous, IdentityEndpoints.TokenRoute, new() { ["grant_type"] = IdentityEndpoints.WechatCodeGrantType, ["code"] = "scan-1", ["state"] = state });
        var problem = await AuthApi.ReadProblemAsync(first);
        problem.Code.ShouldBe("auth.wechat.not_bound");
        var ticket = problem.Args!.Value.GetProperty("bindTicket").GetString()!;

        // 手机号 + 验证码绑定并登录
        (await AuthApi.SendCodeAsync(anonymous, phone)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var bind = await PostFormAsync(anonymous, IdentityEndpoints.TokenRoute, new()
        {
            ["grant_type"] = IdentityEndpoints.WechatBindGrantType,
            ["bind_ticket"] = ticket,
            ["phone"] = phone,
            ["code"] = fixture.Sms.LastCodeSentTo(phone),
        });
        bind.StatusCode.ShouldBe(HttpStatusCode.OK, await bind.Content.ReadAsStringAsync(CancellationToken));

        // 之后直接扫码登录
        using var again = await PostFormAsync(anonymous, IdentityEndpoints.TokenRoute, new() { ["grant_type"] = IdentityEndpoints.WechatCodeGrantType, ["code"] = "scan-2", ["state"] = state });
        again.StatusCode.ShouldBe(HttpStatusCode.OK, await again.Content.ReadAsStringAsync(CancellationToken));
        var payload = AuthApi.DecodePayload((await AuthApi.ReadTokenAsync(again)).AccessToken);
        payload.GetProperty("sub").GetString().ShouldBe(userId.ToString());
        payload.GetProperty("tenant_id").GetString().ShouldBe(tenantId.ToString());
    }

    [Fact]
    public async Task WechatLogin_InvalidStateOrRejectedCode_IsAuthorizeFailed()
    {
        using var anonymous = fixture.CreateClient();
        var info = await anonymous.GetFromJsonAsync<JsonElement>(new Uri(IdentityEndpoints.WechatAuthorizeRoute, UriKind.Relative), CancellationToken);

        using var badState = await PostFormAsync(anonymous, IdentityEndpoints.TokenRoute, new() { ["grant_type"] = IdentityEndpoints.WechatCodeGrantType, ["code"] = "x", ["state"] = "forged" });
        (await AuthApi.ReadProblemAsync(badState)).Code.ShouldBe("auth.wechat.authorize_failed");

        using var badCode = await PostFormAsync(anonymous, IdentityEndpoints.TokenRoute, new()
        {
            ["grant_type"] = IdentityEndpoints.WechatCodeGrantType,
            ["code"] = "never-mapped",
            ["state"] = info.GetProperty("state").GetString()!,
        });
        (await AuthApi.ReadProblemAsync(badCode)).Code.ShouldBe("auth.wechat.authorize_failed");
    }

    [Fact]
    public async Task OperatorPassword_SetAfterSmsLogin_ThenPasswordLoginWorks()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone);
        using var anonymous = fixture.CreateClient();
        using (var sent = await anonymous.PostAsJsonAsync(new Uri(Platform.Identity.Operators.OperatorEndpoints.SmsCodesRoute, UriKind.Relative), new { phone }, CancellationToken))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var login = await PostFormAsync(anonymous, Platform.Identity.Operators.OperatorEndpoints.TokenRoute, new()
        {
            ["grant_type"] = Platform.Identity.Operators.OperatorEndpoints.SmsCodeGrantType,
            ["phone"] = phone,
            ["code"] = fixture.Sms.LastCodeSentTo(phone),
        });
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync(CancellationToken));
        using var authed = fixture.CreateClient((await AuthApi.ReadTokenAsync(login)).AccessToken);
        using var set = await authed.PutAsJsonAsync(new Uri(Platform.Identity.Operators.OperatorEndpoints.PasswordRoute, UriKind.Relative), new { newPassword = Password }, CancellationToken);
        set.StatusCode.ShouldBe(HttpStatusCode.NoContent, await set.Content.ReadAsStringAsync(CancellationToken));

        using var byPassword = await PostFormAsync(anonymous, Platform.Identity.Operators.OperatorEndpoints.TokenRoute, new()
        {
            ["grant_type"] = Platform.Identity.Operators.OperatorEndpoints.PasswordGrantType,
            ["phone"] = phone,
            ["password"] = Password,
        });
        byPassword.StatusCode.ShouldBe(HttpStatusCode.OK, await byPassword.Content.ReadAsStringAsync(CancellationToken));
        using var wrong = await PostFormAsync(anonymous, Platform.Identity.Operators.OperatorEndpoints.TokenRoute, new()
        {
            ["grant_type"] = Platform.Identity.Operators.OperatorEndpoints.PasswordGrantType,
            ["phone"] = phone,
            ["password"] = "Wrong-pass-9",
        });
        (await AuthApi.ReadProblemAsync(wrong)).Code.ShouldBe("auth.password.invalid");
    }

    [Fact]
    public async Task OperatorWechat_BindWithSmsCode_ThenScanLogsIn_AndTenantStateIsRejected()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone);
        using var anonymous = fixture.CreateClient();
        var openId = "o-ops-" + Guid.CreateVersion7().ToString("N");
        fixture.Wechat.Map("ops-scan-1", openId);
        fixture.Wechat.Map("ops-scan-2", openId);
        var ops = Platform.Identity.Operators.OperatorEndpoints.TokenRoute;
        const string codeGrant = Platform.Identity.Operators.OperatorEndpoints.WechatCodeGrantType;

        var info = await anonymous.GetFromJsonAsync<JsonElement>(new Uri(Platform.Identity.Operators.OperatorEndpoints.WechatAuthorizeRoute, UriKind.Relative), CancellationToken);
        info.GetProperty("redirectUri").GetString().ShouldBe("https://example.test/ops/login/wechat");
        var state = info.GetProperty("state").GetString()!;

        // 租户入口的 state 不能用在运营入口
        var tenantInfo = await anonymous.GetFromJsonAsync<JsonElement>(new Uri(IdentityEndpoints.WechatAuthorizeRoute, UriKind.Relative), CancellationToken);
        using var crossed = await PostFormAsync(anonymous, ops, new() { ["grant_type"] = codeGrant, ["code"] = "ops-scan-1", ["state"] = tenantInfo.GetProperty("state").GetString()! });
        (await AuthApi.ReadProblemAsync(crossed)).Code.ShouldBe("auth.wechat.authorize_failed");

        using var first = await PostFormAsync(anonymous, ops, new() { ["grant_type"] = codeGrant, ["code"] = "ops-scan-1", ["state"] = state });
        var problem = await AuthApi.ReadProblemAsync(first);
        problem.Code.ShouldBe("auth.wechat.not_bound");
        var ticket = problem.Args!.Value.GetProperty("bindTicket").GetString()!;

        using (var sent = await anonymous.PostAsJsonAsync(new Uri(Platform.Identity.Operators.OperatorEndpoints.SmsCodesRoute, UriKind.Relative), new { phone }, CancellationToken))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var bind = await PostFormAsync(anonymous, ops, new()
        {
            ["grant_type"] = Platform.Identity.Operators.OperatorEndpoints.WechatBindGrantType,
            ["bind_ticket"] = ticket,
            ["phone"] = phone,
            ["code"] = fixture.Sms.LastCodeSentTo(phone),
        });
        bind.StatusCode.ShouldBe(HttpStatusCode.OK, await bind.Content.ReadAsStringAsync(CancellationToken));

        using var again = await PostFormAsync(anonymous, ops, new() { ["grant_type"] = codeGrant, ["code"] = "ops-scan-2", ["state"] = state });
        again.StatusCode.ShouldBe(HttpStatusCode.OK, await again.Content.ReadAsStringAsync(CancellationToken));
        AuthApi.DecodePayload((await AuthApi.ReadTokenAsync(again)).AccessToken).TryGetProperty("tenant_id", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WechatLogin_StateFromAnotherBrowser_IsRejected(bool forOperator)
    {
        // 登录 CSRF：攻击者在自己的浏览器取 state、扫码得到 code，再把 code + state 塞给受害者的浏览器。
        // state 绑定发起浏览器的 Cookie，受害者的浏览器没有它，必须被拒绝，且不能换取任何令牌
        var attacker = fixture.CreateClient();
        var victim = fixture.CreateClient();
        fixture.Wechat.Map("csrf-scan", "o-csrf-" + Guid.CreateVersion7().ToString("N"));
        var authorize = forOperator ? Platform.Identity.Operators.OperatorEndpoints.WechatAuthorizeRoute : IdentityEndpoints.WechatAuthorizeRoute;
        var token = forOperator ? Platform.Identity.Operators.OperatorEndpoints.TokenRoute : IdentityEndpoints.TokenRoute;
        var grant = forOperator ? Platform.Identity.Operators.OperatorEndpoints.WechatCodeGrantType : IdentityEndpoints.WechatCodeGrantType;
        var info = await attacker.GetFromJsonAsync<JsonElement>(new Uri(authorize, UriKind.Relative), CancellationToken);

        using var response = await PostFormAsync(victim, token, new() { ["grant_type"] = grant, ["code"] = "csrf-scan", ["state"] = info.GetProperty("state").GetString()! });

        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("auth.wechat.authorize_failed");
    }
}
