using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary><see cref="SystemDbContext"/> 后门：平台角色、跨租户可见。数据库角色与 RLS 结构的审计见 TenantIsolation.Tests（QA-002）。</summary>
public class SystemDbContextTests(PostgresFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SystemDbContext_SeesAllTenants()
    {
        var tenants = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        foreach (var tenantId in tenants)
        {
            await using var scope = fixture.CreateScope(tenantId);
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            context.Probes.Add(new Probe { Name = "x" });
            await context.SaveChangesAsync(CancellationToken);
        }

        await using (var scope = fixture.CreateScope(tenantId: null))
        {
            var counter = ActivatorUtilities.CreateInstance<CrossTenantProbeCounter>(scope.ServiceProvider);
            (await counter.CountTenantsAsync(tenants, CancellationToken)).ShouldBe(2);
        }
    }

    [Fact]
    public async Task SystemDbContext_UsesPlatformRole()
    {
        await using var scope = fixture.CreateScope(tenantId: null);
        var counter = ActivatorUtilities.CreateInstance<CrossTenantProbeCounter>(scope.ServiceProvider);

        (await counter.CurrentUserAsync(CancellationToken)).ShouldBe("erp_platform");
        scope.ServiceProvider.GetRequiredService<ITenantContext>().IsResolved.ShouldBeFalse();
    }

    /// <summary>跨租户统计的示例：只有 [PlatformOperation] 类可以注入 <see cref="SystemDbContext"/>（T4）。</summary>
    [PlatformOperation]
    private sealed class CrossTenantProbeCounter(SystemDbContext systemDbContext)
    {
        public Task<int> CountTenantsAsync(Guid[] tenantIds, CancellationToken cancellationToken) =>
            systemDbContext.Database
                .SqlQuery<int>($"SELECT count(DISTINCT tenant_id)::int AS \"Value\" FROM basedata.probe WHERE tenant_id = ANY({tenantIds})")
                .SingleAsync(cancellationToken);

        public Task<string> CurrentUserAsync(CancellationToken cancellationToken) =>
            systemDbContext.Database.SqlQuery<string>($"SELECT current_user::text AS \"Value\"").SingleAsync(cancellationToken);
    }
}
