using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Identity.Operators;
using Platform.Kernel.Accounts;

namespace Platform.Identity.IntegrationTests;

/// <summary>运营后台账号与登录（BE-401，PRD F-A08）。</summary>
public class OperatorAccountTests(IdentityHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Login_AsOperator_IssuesTokenWithoutTenant()
    {
        var phone = AuthApi.NewPhone();
        var id = await fixture.RegisterOperatorAsync(phone, OperatorRoles.SuperAdmin);

        var token = await OperatorSignInAsync(phone);

        var payload = AuthApi.DecodePayload(token.AccessToken);
        payload.GetProperty("sub").GetString().ShouldBe(id.ToString());
        payload.GetProperty("ops_role").GetString().ShouldBe(OperatorRoles.SuperAdmin);
        payload.TryGetProperty("tenant_id", out _).ShouldBeFalse("运营令牌不带租户，租户数据层因此查不到任何租户数据");

        using var client = fixture.CreateClient(token.AccessToken);
        var me = await client.GetFromJsonAsync<OperatorAccountDto>(OperatorEndpoints.CurrentOperatorRoute, _json, CancellationToken);
        me!.Id.ShouldBe(id);
        me.Phone.ShouldBe(phone);
        me.IsEnabled.ShouldBeTrue();
    }

    [Fact]
    public async Task SendCode_ForUnknownOrTenantOnlyPhone_ReturnsLoginUnavailableWithoutSms()
    {
        var tenantOnly = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(tenantOnly);
        using var client = fixture.CreateClient();

        foreach (var phone in new[] { tenantOnly, AuthApi.NewPhone() })
        {
            using var response = await SendOperatorCodeAsync(client, phone);

            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("auth.login.unavailable");
            fixture.Sms.CodesSentTo(phone).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task SamePhoneAsOperatorAndTenantUser_BothEntrancesWork_CodesAreNotInterchangeable()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone);
        var tenant = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        // 运营入口取的验证码，不能拿去登录租户
        (await SendOperatorCodeAsync(client, phone)).Dispose();
        var operatorCode = fixture.Sms.LastCodeSentTo(phone);
        using (var crossed = await AuthApi.LoginAsync(client, phone, operatorCode))
        {
            crossed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await AuthApi.ReadProblemAsync(crossed)).Code.ShouldBe("auth.sms.code_invalid");
        }

        // 运营验证码本身仍可用于运营登录
        using (var login = await OperatorLoginAsync(client, phone, operatorCode))
        {
            login.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // 租户入口照常可用，令牌带的是租户
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        var tenantToken = await AuthApi.SignInAsync(fixture, client, phone);
        AuthApi.DecodePayload(tenantToken.AccessToken).GetProperty("tenant_id").GetString().ShouldBe(tenant.TenantId.ToString());
    }

    [Fact]
    public async Task OperatorToken_CannotReachTenantApi()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone, OperatorRoles.SuperAdmin);
        var token = await OperatorSignInAsync(phone);
        using var client = fixture.CreateClient(token.AccessToken);

        foreach (var route in new[] { "/api/kernel/menus", IdentityEndpoints.CurrentUserRoute, IdentityEndpoints.SessionsRoute })
        {
            using var response = await client.GetAsync(new Uri(route, UriKind.Relative), CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, route);
            (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("perm.function.denied");
        }
    }

    [Fact]
    public async Task TenantToken_CannotReachOperatorApi()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);
        using var client = fixture.CreateClient(token.AccessToken);

        foreach (var route in new[] { OperatorEndpoints.CurrentOperatorRoute, OperatorEndpoints.AccountsRoute, OperatorEndpoints.AuditLogsRoute })
        {
            using var response = await client.GetAsync(new Uri(route, UriKind.Relative), CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, route);
        }
    }

    [Theory]
    [InlineData(OperatorEndpoints.CurrentOperatorRoute)]
    [InlineData(OperatorEndpoints.AccountsRoute)]
    [InlineData(OperatorEndpoints.AuditLogsRoute)]
    public async Task WithoutToken_ReturnsUnauthorized(string route)
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync(new Uri(route, UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SuperAdmin_CreatesAccount_NewAccountCanLogin_AndIsLogged()
    {
        var admin = await SignInAdminAsync();
        using var client = fixture.CreateClient(admin.Token.AccessToken);
        var phone = AuthApi.NewPhone();

        using var created = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone, name = " 小王 ", role = "operator" }, CancellationToken);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var account = (await created.Content.ReadFromJsonAsync<OperatorAccountDto>(_json, CancellationToken))!;
        account.Name.ShouldBe("小王");
        account.Role.ShouldBe(OperatorRoles.Operator);
        created.Headers.Location!.ToString().ShouldEndWith(account.Id.ToString());

        var token = await OperatorSignInAsync(phone);
        AuthApi.DecodePayload(token.AccessToken).GetProperty("ops_role").GetString().ShouldBe(OperatorRoles.Operator);

        var logs = await ListLogsAsync(client, operatorId: admin.Id);
        logs.ShouldContain(log => log.Action == OperatorAuditActions.AccountCreate && log.TargetId == account.Id.ToString());
        logs.ShouldContain(log => log.Action == OperatorAuditActions.Login && log.OperatorId == admin.Id);
    }

    [Fact]
    public async Task Create_WithDefaultRole_IsOperator_AndListIncludesIt()
    {
        var admin = await SignInAdminAsync();
        using var client = fixture.CreateClient(admin.Token.AccessToken);
        var phone = AuthApi.NewPhone();

        using var created = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone, name = "小李" }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var page = (await client.GetFromJsonAsync<OperatorPage<OperatorAccountDto>>($"{OperatorEndpoints.AccountsRoute}?pageSize=200", _json, CancellationToken))!;
        page.Items.ShouldContain(item => item.Phone == phone && item.Role == OperatorRoles.Operator && item.IsEnabled);
        page.Total.ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Create_DuplicatePhone_Returns422_ButTenantUserPhoneIsAllowed()
    {
        var admin = await SignInAdminAsync();
        using var client = fixture.CreateClient(admin.Token.AccessToken);
        var existing = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(existing);
        var tenantUserPhone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(tenantUserPhone);

        using var duplicated = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone = existing, name = "重复" }, CancellationToken);
        using var sharedWithTenant = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone = tenantUserPhone, name = "兼任" }, CancellationToken);

        duplicated.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(duplicated)).Code.ShouldBe("ops.account.phone_duplicated");
        sharedWithTenant.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("123", "名", "operator")]
    [InlineData("", "名", "operator")]
    [InlineData("13900000001", "", "operator")]
    [InlineData("13900000001", "名", "boss")]
    public async Task Create_WithInvalidInput_ReturnsValidationErrors(string phone, string name, string role)
    {
        var admin = await SignInAdminAsync();
        using var client = fixture.CreateClient(admin.Token.AccessToken);

        using var response = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone, name, role }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe("common.validation.failed");
    }

    [Fact]
    public async Task PlainOperator_CannotManageAccountsOrReadLogs()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone, OperatorRoles.Operator);
        var token = await OperatorSignInAsync(phone);
        using var client = fixture.CreateClient(token.AccessToken);

        using var me = await client.GetAsync(new Uri(OperatorEndpoints.CurrentOperatorRoute, UriKind.Relative), CancellationToken);
        using var list = await client.GetAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), CancellationToken);
        using var create = await client.PostAsJsonAsync(new Uri(OperatorEndpoints.AccountsRoute, UriKind.Relative), new { phone = AuthApi.NewPhone(), name = "x" }, CancellationToken);
        using var logs = await client.GetAsync(new Uri(OperatorEndpoints.AuditLogsRoute, UriKind.Relative), CancellationToken);

        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        list.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        create.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        logs.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Disable_BlocksLogin_RevokesSessionsAtOnce_AndRefresh()
    {
        var admin = await SignInAdminAsync();
        using var adminClient = fixture.CreateClient(admin.Token.AccessToken);
        var phone = AuthApi.NewPhone();
        var id = await fixture.RegisterOperatorAsync(phone);
        var token = await OperatorSignInAsync(phone);
        using var operatorClient = fixture.CreateClient(token.AccessToken);
        (await operatorClient.GetAsync(new Uri(OperatorEndpoints.CurrentOperatorRoute, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var disabled = await adminClient.PostAsync(new Uri($"{OperatorEndpoints.AccountsRoute}/{id}/disable", UriKind.Relative), content: null, CancellationToken);
        disabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await disabled.Content.ReadFromJsonAsync<OperatorAccountDto>(_json, CancellationToken))!.IsEnabled.ShouldBeFalse();

        // 已签发的访问令牌立即失效
        using var afterDisable = await operatorClient.GetAsync(new Uri(OperatorEndpoints.CurrentOperatorRoute, UriKind.Relative), CancellationToken);
        afterDisable.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // 刷新令牌不能再续期
        using var anonymous = fixture.CreateClient();
        using var refreshed = await OperatorRefreshAsync(anonymous, token.RefreshToken!);
        refreshed.IsSuccessStatusCode.ShouldBeFalse();

        // 不能再取验证码、登录
        fixture.Time.Advance(TimeSpan.FromMinutes(2));
        using var send = await SendOperatorCodeAsync(anonymous, phone);
        send.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(send)).Code.ShouldBe("auth.login.unavailable");

        var logs = await ListLogsAsync(adminClient, operatorId: admin.Id);
        logs.ShouldContain(log => log.Action == OperatorAuditActions.AccountDisable && log.TargetId == id.ToString());
    }

    [Fact]
    public async Task Enable_AfterDisable_AllowsLoginAgain()
    {
        var admin = await SignInAdminAsync();
        using var adminClient = fixture.CreateClient(admin.Token.AccessToken);
        var phone = AuthApi.NewPhone();
        var id = await fixture.RegisterOperatorAsync(phone);

        (await adminClient.PostAsync(new Uri($"{OperatorEndpoints.AccountsRoute}/{id}/disable", UriKind.Relative), content: null, CancellationToken)).Dispose();
        using var enabled = await adminClient.PostAsync(new Uri($"{OperatorEndpoints.AccountsRoute}/{id}/enable", UriKind.Relative), content: null, CancellationToken);
        enabled.StatusCode.ShouldBe(HttpStatusCode.OK);

        var token = await OperatorSignInAsync(phone);
        token.AccessToken.ShouldNotBeNullOrEmpty();
        var logs = await ListLogsAsync(adminClient, operatorId: admin.Id);
        logs.ShouldContain(log => log.Action == OperatorAuditActions.AccountEnable && log.TargetId == id.ToString());
    }

    [Fact]
    public async Task Disable_Self_Returns422_AndUnknownAccount_Returns404()
    {
        var admin = await SignInAdminAsync();
        using var client = fixture.CreateClient(admin.Token.AccessToken);

        using var self = await client.PostAsync(new Uri($"{OperatorEndpoints.AccountsRoute}/{admin.Id}/disable", UriKind.Relative), content: null, CancellationToken);
        using var unknown = await client.PostAsync(new Uri($"{OperatorEndpoints.AccountsRoute}/{Guid.CreateVersion7()}/disable", UriKind.Relative), content: null, CancellationToken);

        self.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AuthApi.ReadProblemAsync(self)).Code.ShouldBe("ops.account.self_disable");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Refresh_RenewsOperatorToken_AndKeepsItTenantFree()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone, OperatorRoles.SuperAdmin);
        var token = await OperatorSignInAsync(phone);
        using var anonymous = fixture.CreateClient();

        using var refreshed = await OperatorRefreshAsync(anonymous, token.RefreshToken!);

        refreshed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var renewed = await AuthApi.ReadTokenAsync(refreshed);
        var payload = AuthApi.DecodePayload(renewed.AccessToken);
        payload.GetProperty("ops_role").GetString().ShouldBe(OperatorRoles.SuperAdmin);
        payload.TryGetProperty("tenant_id", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task RefreshTokens_AreNotInterchangeableBetweenEntrances()
    {
        var operatorPhone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(operatorPhone);
        var tenantPhone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(tenantPhone);
        using var anonymous = fixture.CreateClient();
        var operatorToken = await OperatorSignInAsync(operatorPhone);
        var tenantToken = await AuthApi.SignInAsync(fixture, anonymous, tenantPhone);

        // 租户的刷新令牌在运营入口、运营的刷新令牌在租户入口，都不能续期
        using var tenantAtOperator = await OperatorRefreshAsync(anonymous, tenantToken.RefreshToken!);
        using var operatorAtTenant = await AuthApi.RefreshAsync(anonymous, operatorToken.RefreshToken!);

        tenantAtOperator.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        operatorAtTenant.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GrantTypes_AreNotInterchangeableBetweenEntrances()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterOperatorAsync(phone);
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await SendOperatorCodeAsync(client, phone)).Dispose();
        var code = fixture.Sms.LastCodeSentTo(phone);

        using var tenantGrantAtOperator = await PostFormAsync(client, OperatorEndpoints.TokenRoute, new() { ["grant_type"] = IdentityEndpoints.SmsCodeGrantType, ["phone"] = phone, ["code"] = code });
        using var operatorGrantAtTenant = await PostFormAsync(client, IdentityEndpoints.TokenRoute, new() { ["grant_type"] = OperatorEndpoints.SmsCodeGrantType, ["phone"] = phone, ["code"] = code });

        tenantGrantAtOperator.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        operatorGrantAtTenant.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task EnsureInitialSuperAdmin_WhenOneExists_DoesNothing()
    {
        await fixture.RegisterOperatorAsync(AuthApi.NewPhone(), OperatorRoles.SuperAdmin);
        var phone = AuthApi.NewPhone();

        await using var scope = fixture.Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<OperatorAccountStore>()
            .EnsureInitialSuperAdminAsync(phone, "admin", CancellationToken);

        created.ShouldBeFalse();
        (await scope.ServiceProvider.GetRequiredService<OperatorAccountStore>().FindActiveByPhoneAsync(phone, CancellationToken)).ShouldBeNull();
    }

    private async Task<(Guid Id, TokenResponse Token)> SignInAdminAsync()
    {
        var phone = AuthApi.NewPhone();
        var id = await fixture.RegisterOperatorAsync(phone, OperatorRoles.SuperAdmin);
        return (id, await OperatorSignInAsync(phone));
    }

    private async Task<TokenResponse> OperatorSignInAsync(string phone)
    {
        using var client = fixture.CreateClient();
        using (var sent = await SendOperatorCodeAsync(client, phone))
        {
            sent.StatusCode.ShouldBe(HttpStatusCode.OK, await sent.Content.ReadAsStringAsync(CancellationToken));
        }

        using var response = await OperatorLoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await AuthApi.ReadTokenAsync(response);
    }

    private static Task<HttpResponseMessage> SendOperatorCodeAsync(HttpClient client, string phone) =>
        client.PostAsJsonAsync(new Uri(OperatorEndpoints.SmsCodesRoute, UriKind.Relative), new { phone }, CancellationToken);

    private static Task<HttpResponseMessage> OperatorLoginAsync(HttpClient client, string phone, string code) =>
        PostFormAsync(client, OperatorEndpoints.TokenRoute, new() { ["grant_type"] = OperatorEndpoints.SmsCodeGrantType, ["phone"] = phone, ["code"] = code });

    private static Task<HttpResponseMessage> OperatorRefreshAsync(HttpClient client, string refreshToken) =>
        PostFormAsync(client, OperatorEndpoints.TokenRoute, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken });

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string route, Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(new Uri(route, UriKind.Relative), content, CancellationToken);
    }

    private static async Task<IReadOnlyList<OperatorAuditLogDto>> ListLogsAsync(HttpClient client, Guid operatorId)
    {
        var page = await client.GetFromJsonAsync<OperatorPage<OperatorAuditLogDto>>($"{OperatorEndpoints.AuditLogsRoute}?operatorId={operatorId}&pageSize=200", _json, CancellationToken);
        return page!.Items;
    }
}
