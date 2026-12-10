using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Platform.Identity.Sms;

namespace Platform.Identity.UnitTests;

public class LoginRulesTests
{
    [Fact]
    public void Defaults_MatchPrd()
    {
        // PRD F-A01 规则 2、3，F-A05
        var options = new PlatformIdentityOptions();

        options.AccessTokenLifetime.ShouldBe(TimeSpan.FromMinutes(15));
        options.SessionLifetime.ShouldBe(TimeSpan.FromDays(7));
        options.Sms.CodeLifetime.ShouldBe(TimeSpan.FromMinutes(5));
        options.Sms.MaxAttempts.ShouldBe(5);
        options.Sms.ResendInterval.ShouldBe(TimeSpan.FromSeconds(60));
        options.Sms.PhoneDailyLimit.ShouldBe(10);
        options.Sms.IpDailyLimit.ShouldBeGreaterThan(0);
        options.Sms.DeviceDailyLimit.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void GeneratedCodes_AreSixDigits()
    {
        var codes = Enumerable.Range(0, 2000).Select(_ => SmsCodeHasher.Generate()).ToList();

        codes.ShouldAllBe(code => code.Length == 6 && code.All(char.IsAsciiDigit));
        codes.Distinct().Count().ShouldBeGreaterThan(1900);
    }

    [Fact]
    public void Hash_MatchesOnlySameCodeAndRecord()
    {
        var id = Guid.CreateVersion7();
        var hash = SmsCodeHasher.Hash(id, "012345");

        SmsCodeHasher.Matches(id, "012345", hash).ShouldBeTrue();
        SmsCodeHasher.Matches(id, "012346", hash).ShouldBeFalse();
        SmsCodeHasher.Matches(id, "12345", hash).ShouldBeFalse();
        SmsCodeHasher.Matches(Guid.CreateVersion7(), "012345", hash).ShouldBeFalse();
    }

    [Theory]
    [InlineData("13800138000", "13800138000")]
    [InlineData(" 13800138000 ", "13800138000")]
    [InlineData("1380013800", null)]
    [InlineData("138001380001", null)]
    [InlineData("23800138000", null)]
    [InlineData("+8613800138000", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Phone_IsNormalizedOrRejected(string? input, string? expected)
    {
        PhoneNumber.Normalize(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData("2026-12-10T15:59:59Z", "2026-12-09T16:00:00Z")]
    [InlineData("2026-12-10T16:00:00Z", "2026-12-10T16:00:00Z")]
    [InlineData("2026-12-10T03:00:00Z", "2026-12-09T16:00:00Z")]
    public void StartOfDay_UsesConfiguredTimeZone(string now, string expected)
    {
        SmsVerificationService.StartOfDay(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), "Asia/Shanghai")
            .ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Production_WithoutCertificates_RefusesToStart()
    {
        var exception = Should.Throw<InvalidOperationException>(() => AddIdentity(Environments.Production));

        exception.Message.ShouldContain("Identity:");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void NonProduction_UsesEphemeralKeysAndLogSender(string environment)
    {
        Should.NotThrow(() => AddIdentity(environment));
    }

    private static void AddIdentity(string environmentName)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        new ServiceCollection().AddPlatformIdentity(new ConfigurationBuilder().Build(), environment);
    }
}
