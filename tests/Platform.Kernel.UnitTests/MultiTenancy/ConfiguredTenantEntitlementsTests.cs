using Microsoft.Extensions.Configuration;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.UnitTests.MultiTenancy;

public class ConfiguredTenantEntitlementsTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static ConfiguredTenantEntitlements Create(params (string Key, string Value)[] settings) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(settings.Select(item => KeyValuePair.Create(item.Key, (string?)item.Value))).Build());

    [Fact]
    public async Task NothingConfigured_IsUnlimited() =>
        (await Create().GetUserLimitAsync(Guid.CreateVersion7(), CancellationToken)).ShouldBeNull();

    [Fact]
    public async Task TenantSpecificLimit_WinsOverTheDefault()
    {
        var tenant = Guid.CreateVersion7();
        var entitlements = Create(("Tenancy:UserLimit", "50"), ($"Tenancy:UserLimits:{tenant}", "5"));

        (await entitlements.GetUserLimitAsync(tenant, CancellationToken)).ShouldBe(5);
        (await entitlements.GetUserLimitAsync(Guid.CreateVersion7(), CancellationToken)).ShouldBe(50);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1.5")]
    public async Task InvalidValue_Throws_InsteadOfSilentlyUnlimited(string value) =>
        await Should.ThrowAsync<InvalidOperationException>(() => Create(("Tenancy:UserLimit", value)).GetUserLimitAsync(Guid.CreateVersion7(), CancellationToken));
}
