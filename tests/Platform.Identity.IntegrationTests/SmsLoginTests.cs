using System.Net;
using System.Net.Http.Json;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace Platform.Identity.IntegrationTests;

/// <summary>验证码登录（PRD F-A01 验收）：正确登录、过期、错误超限、未知或停用账号统一提示、一次性验证码。</summary>
public class SmsLoginTests(IdentityHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CorrectCode_IssuesTokensCarryingTenantAndUser()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        var token = await AuthApi.SignInAsync(fixture, client, phone);

        token.TokenType.ShouldBe("Bearer");
        token.ExpiresIn.ShouldBeInRange((15 * 60) - 1, 15 * 60);
        token.RefreshToken.ShouldNotBeNullOrEmpty();
        var claims = AuthApi.DecodePayload(token.AccessToken);
        claims.GetProperty(TenantClaimTypes.TenantId).GetString().ShouldBe(account.TenantId.ToString());
        claims.GetProperty(TenantClaimTypes.UserId).GetString().ShouldBe(account.UserId.ToString());
    }

    [Fact]
    public async Task AccessToken_EstablishesTenantContext()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var anonymous = fixture.CreateClient();
        var token = await AuthApi.SignInAsync(fixture, anonymous, phone);

        using var client = fixture.CreateClient(token.AccessToken);
        var whoAmI = await client.GetFromJsonAsync<WhoAmI>(IdentityHostFixture.WhoAmIPath, CancellationToken);

        whoAmI.ShouldBe(new WhoAmI(account.TenantId, account.UserId));
    }

    [Fact]
    public async Task NoOrForgedToken_LeavesTenantUnresolved()
    {
        using var anonymous = fixture.CreateClient();
        (await anonymous.GetFromJsonAsync<WhoAmI>(IdentityHostFixture.WhoAmIPath, CancellationToken)).ShouldBe(new WhoAmI(null, null));

        using var forged = fixture.CreateClient("eyJhbGciOiJub25lIn0.eyJ0ZW5hbnRfaWQiOiIwMTkzMDAwMC0wMDAwLTcwMDAtODAwMC0wMDAwMDAwMDAwMDEifQ.");
        (await forged.GetFromJsonAsync<WhoAmI>(IdentityHostFixture.WhoAmIPath, CancellationToken)).ShouldBe(new WhoAmI(null, null));
    }

    [Fact]
    public async Task TwoTenants_GetTokensForTheirOwnTenant()
    {
        var phoneA = AuthApi.NewPhone();
        var phoneB = AuthApi.NewPhone();
        var accountA = await fixture.RegisterAccountAsync(phoneA);
        var accountB = await fixture.RegisterAccountAsync(phoneB);
        using var client = fixture.CreateClient();

        var tokenA = await AuthApi.SignInAsync(fixture, client, phoneA);
        var tokenB = await AuthApi.SignInAsync(fixture, client, phoneB);

        AuthApi.DecodePayload(tokenA.AccessToken).GetProperty(TenantClaimTypes.TenantId).GetString().ShouldBe(accountA.TenantId.ToString());
        AuthApi.DecodePayload(tokenB.AccessToken).GetProperty(TenantClaimTypes.TenantId).GetString().ShouldBe(accountB.TenantId.ToString());
    }

    [Fact]
    public async Task UnknownAndDisabledPhones_GetTheSameUnavailableErrorAndNoSms()
    {
        var unknown = AuthApi.NewPhone();
        var disabled = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(disabled);
        await fixture.SetEnabledAsync(account.UserId, enabled: false);
        using var client = fixture.CreateClient();

        using var unknownResponse = await AuthApi.SendCodeAsync(client, unknown);
        using var disabledResponse = await AuthApi.SendCodeAsync(client, disabled);

        var unknownProblem = await AuthApi.ReadProblemAsync(unknownResponse);
        var disabledProblem = await AuthApi.ReadProblemAsync(disabledResponse);
        unknownProblem.Status.ShouldBe(422);
        unknownProblem.Code.ShouldBe(AuthErrors.LoginUnavailable.Code);
        unknownProblem.Title.ShouldBe("账号不存在或已停用，请联系管理员");
        (disabledProblem.Status, disabledProblem.Code, disabledProblem.Title).ShouldBe((unknownProblem.Status, unknownProblem.Code, unknownProblem.Title));
        fixture.Sms.CodesSentTo(unknown).ShouldBeEmpty();
        fixture.Sms.CodesSentTo(disabled).ShouldBeEmpty();
    }

    [Fact]
    public async Task AccountDisabledAfterCodeSent_CannotLogIn()
    {
        var phone = AuthApi.NewPhone();
        var account = await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();
        await fixture.SetEnabledAsync(account.UserId, enabled: false);

        using var response = await AuthApi.LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));

        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe(AuthErrors.LoginUnavailable.Code);
    }

    [Fact]
    public async Task WrongCode_IsRejected_AndFifthFailureRequiresNewCode()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();
        var code = fixture.Sms.LastCodeSentTo(phone);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var response = await AuthApi.LoginAsync(client, phone, wrong);
            (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe(AuthErrors.SmsCodeInvalid.Code, $"第 {attempt} 次错误");
        }

        using (var fifth = await AuthApi.LoginAsync(client, phone, wrong))
        {
            (await AuthApi.ReadProblemAsync(fifth)).Code.ShouldBe(AuthErrors.SmsAttemptsExceeded.Code);
        }

        // 用完 5 次后，正确的验证码也不再有效
        using (var correct = await AuthApi.LoginAsync(client, phone, code))
        {
            (await AuthApi.ReadProblemAsync(correct)).Code.ShouldBe(AuthErrors.SmsAttemptsExceeded.Code);
        }

        // 重新获取后可以登录
        fixture.Time.Advance(TimeSpan.FromSeconds(61));
        (await AuthApi.SignInAsync(fixture, client, phone)).AccessToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task ExpiredCode_IsRejected()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();

        fixture.Time.Advance(TimeSpan.FromMinutes(5));
        using var response = await AuthApi.LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));

        var problem = await AuthApi.ReadProblemAsync(response);
        problem.Status.ShouldBe(422);
        problem.Code.ShouldBe(AuthErrors.SmsCodeExpired.Code);
    }

    [Fact]
    public async Task CodeJustBeforeExpiry_IsAccepted()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();

        fixture.Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        using var response = await AuthApi.LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UsedCode_CannotBeReused()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        await AuthApi.SignInAsync(fixture, client, phone);

        using var response = await AuthApi.LoginAsync(client, phone, fixture.Sms.LastCodeSentTo(phone));

        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe(AuthErrors.SmsCodeInvalid.Code);
    }

    [Fact]
    public async Task NewCode_SupersedesPreviousCode()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();
        var first = fixture.Sms.LastCodeSentTo(phone);
        fixture.Time.Advance(TimeSpan.FromSeconds(61));
        (await AuthApi.SendCodeAsync(client, phone)).Dispose();
        var second = fixture.Sms.LastCodeSentTo(phone);

        if (first != second)
        {
            using var stale = await AuthApi.LoginAsync(client, phone, first);
            (await AuthApi.ReadProblemAsync(stale)).Code.ShouldBe(AuthErrors.SmsCodeInvalid.Code);
        }

        using var response = await AuthApi.LoginAsync(client, phone, second);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LoginWithoutRequestingCode_IsRejected()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        using var response = await AuthApi.LoginAsync(client, phone, "123456");

        (await AuthApi.ReadProblemAsync(response)).Code.ShouldBe(AuthErrors.SmsCodeInvalid.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1380013800")]
    [InlineData("23800138000")]
    [InlineData("1380013800a")]
    public async Task InvalidPhone_FailsValidation(string phone)
    {
        using var client = fixture.CreateClient();

        using var response = await AuthApi.SendCodeAsync(client, phone);

        var problem = await AuthApi.ReadProblemAsync(response);
        problem.Status.ShouldBe(400);
        problem.Code.ShouldBe("common.validation.failed");
        problem.Errors!.Value[0].GetProperty("field").GetString().ShouldBe("phone");
    }

    [Fact]
    public async Task SmsProviderFailure_Returns503_AndDoesNotConsumeRateLimit()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        fixture.Sms.Fail = true;
        try
        {
            using var failed = await AuthApi.SendCodeAsync(client, phone);
            (await AuthApi.ReadProblemAsync(failed)).Code.ShouldBe("common.dependency.unavailable");
        }
        finally
        {
            fixture.Sms.Fail = false;
        }

        using var retried = await AuthApi.SendCodeAsync(client, phone);
        retried.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
