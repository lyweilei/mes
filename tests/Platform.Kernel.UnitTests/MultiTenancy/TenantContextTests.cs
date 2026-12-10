using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.UnitTests.MultiTenancy;

public class TenantContextTests
{
    [Fact]
    public void NewContext_IsNotResolved()
    {
        var context = new TenantContext();

        ((ITenantContext)context).IsResolved.ShouldBeFalse();
        context.TenantId.ShouldBeNull();
        context.UserId.ShouldBeNull();
    }

    [Fact]
    public void Initialize_SetsTenantAndUser()
    {
        var context = new TenantContext();
        var tenantId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();

        context.Initialize(tenantId, userId);

        ((ITenantContext)context).IsResolved.ShouldBeTrue();
        context.TenantId.ShouldBe(tenantId);
        context.UserId.ShouldBe(userId);
    }

    [Fact]
    public void Initialize_WithSameValuesTwice_IsIdempotent()
    {
        var context = new TenantContext();
        var tenantId = Guid.CreateVersion7();

        context.Initialize(tenantId, null);
        context.Initialize(tenantId, null);

        context.TenantId.ShouldBe(tenantId);
    }

    [Fact]
    public void Initialize_WithAnotherTenant_Throws()
    {
        var context = new TenantContext();
        context.Initialize(Guid.CreateVersion7(), null);

        Should.Throw<InvalidOperationException>(() => context.Initialize(Guid.CreateVersion7(), null));
    }

    [Fact]
    public void Initialize_WithEmptyTenant_Throws()
    {
        var context = new TenantContext();

        Should.Throw<ArgumentException>(() => context.Initialize(Guid.Empty, null));
    }
}
