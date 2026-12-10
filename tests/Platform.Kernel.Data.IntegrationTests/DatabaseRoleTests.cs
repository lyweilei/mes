using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>数据库角色与 RLS 配置（docs/standards/06 §7、方案 §3.3 第三条），以及 <see cref="SystemDbContext"/> 后门。</summary>
public class DatabaseRoleTests(PostgresFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TenantTable_HasForcedRowLevelSecurityAndPolicy_AndAppRoleIsNotOwner()
    {
        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT c.relrowsecurity, c.relforcerowsecurity, pg_get_userbyid(c.relowner),
                   (SELECT count(*) FROM pg_policies p WHERE p.schemaname = n.nspname AND p.tablename = c.relname AND p.policyname = 'tenant_isolation')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'basedata' AND c.relname = 'probe'
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);

        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        reader.GetBoolean(0).ShouldBeTrue("应启用 RLS");
        reader.GetBoolean(1).ShouldBeTrue("应 FORCE RLS");
        reader.GetString(2).ShouldBe("erp_owner");
        reader.GetInt64(3).ShouldBe(1);
    }

    [Fact]
    public async Task EveryTableInTenantSchemas_HasForcedRowLevelSecurity()
    {
        // 租户 schema 中的每张表都必须有 RLS；EF 迁移历史表不含租户数据，例外
        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname IN ('kernel', 'basedata') AND c.relkind IN ('r', 'p')
              AND c.relname <> '__ef_migrations_history'
              AND NOT (c.relrowsecurity AND c.relforcerowsecurity
                       AND EXISTS (SELECT 1 FROM pg_policies p WHERE p.schemaname = n.nspname AND p.tablename = c.relname))
            """,
            connection);
        var violations = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        while (await reader.ReadAsync(CancellationToken))
        {
            violations.Add(reader.GetString(0));
        }

        violations.ShouldBeEmpty();
    }

    [Fact]
    public async Task AppRole_CannotBypassRowLevelSecurity_PlatformRoleCan()
    {
        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT rolname, rolbypassrls, rolsuper FROM pg_roles WHERE rolname IN ('erp_app', 'erp_platform') ORDER BY rolname", connection);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);

        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2)).ShouldBe(("erp_app", false, false));
        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue();
        (reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2)).ShouldBe(("erp_platform", true, false));
    }

    [Fact]
    public async Task AppRole_CannotAccessPlatformSchema()
    {
        await fixture.ExecuteAsOwnerAsync("CREATE TABLE IF NOT EXISTS platform.role_probe (id uuid PRIMARY KEY)");

        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM platform.role_probe", connection);

        var exception = await Should.ThrowAsync<PostgresException>(() => command.ExecuteScalarAsync(CancellationToken));
        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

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
