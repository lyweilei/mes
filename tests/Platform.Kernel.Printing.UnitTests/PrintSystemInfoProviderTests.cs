using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>系统变量的用户与工厂信息来源（BE-325）。</summary>
public sealed class PrintSystemInfoProviderTests
{
    private sealed class Context(Guid? tenantId, Guid? userId) : ITenantContext
    {
        public Guid? TenantId { get; } = tenantId;

        public Guid? UserId { get; } = userId;
    }

    private sealed class Tenants(TenantFactoryProfile? profile) : ITenantAccessPolicy
    {
        public Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<TenantFactoryProfile?> FindFactoryProfileAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult(profile);
    }

    private sealed class Users(string? name) : IUserNameLookup
    {
        public Task<string?> FindNameAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(name);
    }

    [Fact]
    public async Task Get_CombinesUserNameAndFactoryProfile()
    {
        var provider = new PrintSystemInfoProvider(new Context(Guid.CreateVersion7(), Guid.CreateVersion7()), new Tenants(new TenantFactoryProfile("华东工厂", "王经理", "13800000000")), [new Users("张三")]);

        var info = await provider.GetAsync(CancellationToken.None);

        (info.UserName, info.FactoryName, info.FactoryContact, info.FactoryPhone).ShouldBe(("张三", "华东工厂", "王经理", "13800000000"));
        info.FactoryAddress.ShouldBeNull();
        info.FactoryLogo.ShouldBeNull();
    }

    [Fact]
    public async Task Get_WithoutLookupOrProfile_ReturnsEmptyValues()
    {
        var provider = new PrintSystemInfoProvider(new Context(Guid.CreateVersion7(), Guid.CreateVersion7()), new Tenants(null), []);

        var info = await provider.GetAsync(CancellationToken.None);

        (info.UserName, info.FactoryName, info.FactoryContact, info.FactoryPhone).ShouldBe((null, null, null, null));
    }

    [Fact]
    public async Task Get_WithoutTenantOrUser_DoesNotQuery()
    {
        var provider = new PrintSystemInfoProvider(new Context(null, null), new Tenants(new TenantFactoryProfile("X", null, null)), [new Users("张三")]);

        var info = await provider.GetAsync(CancellationToken.None);

        info.ShouldBe(PrintSystemInfo.Empty, new PrintSystemInfoComparer());
    }

    private sealed class PrintSystemInfoComparer : IEqualityComparer<PrintSystemInfo>
    {
        public bool Equals(PrintSystemInfo? x, PrintSystemInfo? y) =>
            x is not null && y is not null && (x.UserName, x.FactoryName, x.FactoryContact, x.FactoryPhone, x.FactoryAddress) == (y.UserName, y.FactoryName, y.FactoryContact, y.FactoryPhone, y.FactoryAddress);

        public int GetHashCode(PrintSystemInfo obj) => 0;
    }
}
