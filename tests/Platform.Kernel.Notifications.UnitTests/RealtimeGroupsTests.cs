namespace Platform.Kernel.Notifications.UnitTests;

public sealed class RealtimeGroupsTests
{
    [Fact]
    public void GroupNames_CarryTheTenantPrefix()
    {
        var tenant = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();

        RealtimeGroups.Tenant(tenant).ShouldStartWith($"t:{tenant:N}:");
        RealtimeGroups.User(tenant, user).ShouldStartWith($"t:{tenant:N}:");
    }

    [Fact]
    public void SameUserIdInDifferentTenants_NeverSharesAGroup()
    {
        var user = Guid.CreateVersion7();

        RealtimeGroups.User(Guid.CreateVersion7(), user).ShouldNotBe(RealtimeGroups.User(Guid.CreateVersion7(), user));
    }
}
