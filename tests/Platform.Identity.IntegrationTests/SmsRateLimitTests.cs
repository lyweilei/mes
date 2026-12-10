using System.Net;
using Platform.Kernel.Errors;

namespace Platform.Identity.IntegrationTests;

/// <summary>获取验证码的限流（PRD F-A01 规则 3）：同号 60 秒 1 次、每日 10 次；设备每日上限为系统参数。</summary>
public class SmsRateLimitTests(IdentityHostFixture fixture)
{
    [Fact]
    public async Task SamePhoneWithin60Seconds_IsRateLimitedWithRemainingSeconds()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        (await AuthApi.SendCodeAsync(client, phone)).StatusCode.ShouldBe(HttpStatusCode.OK);

        fixture.Time.Advance(TimeSpan.FromSeconds(20));
        using var limited = await AuthApi.SendCodeAsync(client, phone);

        var problem = await AuthApi.ReadProblemAsync(limited);
        problem.Status.ShouldBe(429);
        problem.Code.ShouldBe(AuthErrors.SmsRateLimited.Code);
        problem.Args!.Value.GetProperty("seconds").GetInt32().ShouldBe(40);
        problem.Title.ShouldBe("获取验证码过于频繁，请 40 秒后再试");
        fixture.Sms.CodesSentTo(phone).Count.ShouldBe(1);

        fixture.Time.Advance(TimeSpan.FromSeconds(40));
        using var allowed = await AuthApi.SendCodeAsync(client, phone);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SendSuccess_ReturnsCountdownHints()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        using var response = await AuthApi.SendCodeAsync(client, phone);

        var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        body.GetProperty("resendAfterSeconds").GetInt32().ShouldBe(60);
        body.GetProperty("expiresInSeconds").GetInt32().ShouldBe(300);
    }

    [Fact]
    public async Task SamePhone_IsLimitedTo10PerDay()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();
        MoveToStartOfNextDay();

        for (var sent = 1; sent <= 10; sent++)
        {
            using var response = await AuthApi.SendCodeAsync(client, phone);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, $"第 {sent} 次");
            fixture.Time.Advance(TimeSpan.FromSeconds(61));
        }

        using var eleventh = await AuthApi.SendCodeAsync(client, phone);
        var problem = await AuthApi.ReadProblemAsync(eleventh);
        problem.Status.ShouldBe(429);
        problem.Code.ShouldBe(AuthErrors.SmsDailyLimitReached.Code);

        // 次日恢复
        MoveToStartOfNextDay();
        using var nextDay = await AuthApi.SendCodeAsync(client, phone);
        nextDay.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SameDevice_IsLimitedByConfiguredDailyLimit_IncludingRejectedRequests()
    {
        var device = Guid.CreateVersion7().ToString();
        using var client = fixture.CreateClient();
        MoveToStartOfNextDay();

        // 未登记的手机号也计入设备上限：防止用发送接口枚举手机号
        using (var unknown = await AuthApi.SendCodeAsync(client, AuthApi.NewPhone(), device))
        {
            (await AuthApi.ReadProblemAsync(unknown)).Code.ShouldBe(AuthErrors.LoginUnavailable.Code);
        }

        for (var sent = 2; sent <= IdentityHostFixture.DeviceDailyLimit; sent++)
        {
            var phone = AuthApi.NewPhone();
            await fixture.RegisterAccountAsync(phone);
            using var response = await AuthApi.SendCodeAsync(client, phone, device);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var blocked = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(blocked);
        using var limited = await AuthApi.SendCodeAsync(client, blocked, device);
        (await AuthApi.ReadProblemAsync(limited)).Code.ShouldBe(AuthErrors.SmsDailyLimitReached.Code);
        fixture.Sms.CodesSentTo(blocked).ShouldBeEmpty();

        // 换个设备不受影响
        using var otherDevice = await AuthApi.SendCodeAsync(client, blocked, Guid.CreateVersion7().ToString());
        otherDevice.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ConcurrentSends_ForSamePhone_SendOnlyOnce()
    {
        var phone = AuthApi.NewPhone();
        await fixture.RegisterAccountAsync(phone);
        using var client = fixture.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AuthApi.SendCodeAsync(client, phone)));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests).ShouldBe(4);
        fixture.Sms.CodesSentTo(phone).Count.ShouldBe(1);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    /// <summary>拨到下一个自然日（北京时间）零点后一分钟，避免跨日影响计数。</summary>
    private void MoveToStartOfNextDay()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");
        var local = TimeZoneInfo.ConvertTime(fixture.Time.GetUtcNow(), zone);
        var nextMidnight = new DateTimeOffset(local.Date.AddDays(1), zone.BaseUtcOffset);
        fixture.Time.Advance(nextMidnight - local + TimeSpan.FromMinutes(1));
    }
}
