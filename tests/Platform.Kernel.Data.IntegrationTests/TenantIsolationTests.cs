using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>
/// 两层防护（方案 §3.3）：EF 全局过滤器 + SaveChanges 自动填租户；RLS 对共用连接的手写 SQL 同样生效，且失败即关闭。
/// 每个用例用新的租户 ID，彼此数据互不影响。
/// </summary>
public class TenantIsolationTests(PostgresFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveChanges_NewEntity_FillsTenantIdFromContext()
    {
        var tenantId = Guid.CreateVersion7();
        var probe = new Probe { Name = "a" };

        await using (var scope = fixture.CreateScope(tenantId))
        {
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            context.Probes.Add(probe);
            await context.SaveChangesAsync(CancellationToken);
        }

        probe.TenantId.ShouldBe(tenantId);
        (await PlatformScalarAsync<Guid>($"SELECT tenant_id FROM basedata.probe WHERE id = '{probe.Id}'")).ShouldBe(tenantId);
    }

    [Fact]
    public async Task Query_ByOwnTenant_FindsEntity()
    {
        var probe = await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(probe.TenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

        var found = await context.ExecuteInTransactionAsync(
            token => context.Probes.SingleOrDefaultAsync(item => item.Id == probe.Id, token), CancellationToken);

        found.ShouldNotBeNull().Name.ShouldBe("a");
    }

    [Fact]
    public async Task Query_ByAnotherTenant_ReturnsNothing()
    {
        var probe = await InsertAsync(Guid.CreateVersion7(), "shared-name");

        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

        await context.ExecuteInTransactionAsync(
            async token =>
            {
                (await context.Probes.AnyAsync(item => item.Id == probe.Id, token)).ShouldBeFalse();
                (await context.Probes.FindAsync([probe.Id], token)).ShouldBeNull();
            },
            CancellationToken);
    }

    [Fact]
    public async Task Query_WithoutTenant_ReturnsNothing()
    {
        var probe = await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(tenantId: null);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

        var exists = await context.ExecuteInTransactionAsync(
            token => context.Probes.AnyAsync(item => item.Id == probe.Id, token), CancellationToken);

        exists.ShouldBeFalse();
    }

    [Fact]
    public async Task Query_OutsideTransaction_Throws()
    {
        // 事务外 RLS 变量未设置，查询会静默返回空集；内核改为直接报错，让遗漏事务的代码尽早暴露
        var probe = await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(probe.TenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => context.Probes.ToListAsync(CancellationToken));
        exception.Message.ShouldContain("事务");
    }

    [Fact]
    public async Task ExecuteInTransaction_WithAmbientTransaction_ReusesIt()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);

        await context.ExecuteInTransactionAsync(
            token =>
            {
                context.Database.CurrentTransaction.ShouldBeSameAs(transaction);
                return Task.CompletedTask;
            },
            CancellationToken);

        context.Database.CurrentTransaction.ShouldBeSameAs(transaction);
    }

    [Fact]
    public async Task ExecuteInTransaction_WhenActionFails_RollsBack()
    {
        var tenantId = Guid.CreateVersion7();

        await using (var scope = fixture.CreateScope(tenantId))
        {
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            await Should.ThrowAsync<InvalidOperationException>(() => context.ExecuteInTransactionAsync(
                async token =>
                {
                    context.Probes.Add(new Probe { Name = "rolled-back" });
                    await context.SaveChangesAsync(token);
                    throw new InvalidOperationException("boom");
                },
                CancellationToken));
        }

        (await PlatformScalarAsync<long>($"SELECT count(*) FROM basedata.probe WHERE tenant_id = '{tenantId}'")).ShouldBe(0);
    }

    [Fact]
    public async Task UniqueIndex_IsScopedToTenant()
    {
        // 唯一约束包含 tenant_id（docs/standards/06 §6）：不同租户可以用同一个编码
        await InsertAsync(Guid.CreateVersion7(), "same-code");
        await InsertAsync(Guid.CreateVersion7(), "same-code");
    }

    [Fact]
    public async Task RawSql_InTenantTransaction_SeesOnlyOwnRows()
    {
        // 手写 SQL 不经过 EF 过滤器（相当于 Dapper 或被绕过的过滤器），只靠 RLS
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        await InsertAsync(tenantA, "a1");
        await InsertAsync(tenantA, "a2");
        await InsertAsync(tenantB, "b1");

        await using var scope = fixture.CreateScope(tenantA);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);

        var tenants = await QueryListAsync<Guid>(context, "SELECT DISTINCT tenant_id FROM basedata.probe");

        tenants.ShouldBe([tenantA]);
    }

    [Fact]
    public async Task RawSql_OutsideTransaction_ReturnsNoRowsInsteadOfError()
    {
        // 变量未设置：策略失败即关闭，结果为空集而不是报错放行
        await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

        (await ScalarAsync<long>(context, "SELECT count(*) FROM basedata.probe")).ShouldBe(0);
    }

    [Fact]
    public async Task RawSql_WithoutTenantContext_InTransaction_ReturnsNoRows()
    {
        await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(tenantId: null);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);

        (await ScalarAsync<long>(context, "SELECT count(*) FROM basedata.probe")).ShouldBe(0);
    }

    [Fact]
    public async Task RawSql_InsertForAnotherTenant_IsRejectedByPolicy()
    {
        var tenantA = Guid.CreateVersion7();

        await using var scope = fixture.CreateScope(tenantA);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);

        var exception = await Should.ThrowAsync<PostgresException>(() => ExecuteAsync(
            context, $"INSERT INTO basedata.probe (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 'x')"));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task RawSql_UpdateAndDeleteOfAnotherTenant_AffectNoRows()
    {
        var victim = await InsertAsync(Guid.CreateVersion7(), "victim");

        await using (var scope = fixture.CreateScope(Guid.CreateVersion7()))
        {
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);

            (await ExecuteAsync(context, $"UPDATE basedata.probe SET name = 'hacked' WHERE id = '{victim.Id}'")).ShouldBe(0);
            (await ExecuteAsync(context, $"DELETE FROM basedata.probe WHERE id = '{victim.Id}'")).ShouldBe(0);
            await transaction.CommitAsync(CancellationToken);
        }

        (await PlatformScalarAsync<string>($"SELECT name FROM basedata.probe WHERE id = '{victim.Id}'")).ShouldBe("victim");
    }

    [Fact]
    public async Task SameConnection_ServingTwoTenantsInTurn_DoesNotLeakTenant()
    {
        // 连接池只有一条连接：两个租户的请求先后用到同一个后端进程（方案 §3.3「同一连接先后服务两个租户」）
        var builder = new NpgsqlConnectionStringBuilder(fixture.AppConnectionString) { MaxPoolSize = 1 };
        await using var services = fixture.BuildServices(builder.ConnectionString);
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();

        int pidA;
        await using (var scope = PostgresFixture.CreateScope(services, tenantA))
        {
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            context.Probes.Add(new Probe { Name = "a" });
            await context.SaveChangesAsync(CancellationToken);

            await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
            pidA = await ScalarAsync<int>(context, "SELECT pg_backend_pid()");
            (await QueryListAsync<Guid>(context, "SELECT tenant_id FROM basedata.probe")).ShouldBe([tenantA]);
            await transaction.CommitAsync(CancellationToken);
        }

        await using (var scope = PostgresFixture.CreateScope(services, tenantB))
        {
            var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();

            // 事务外：上一个租户的事务级变量已失效（空串），策略不报错且看不到任何行
            (await ScalarAsync<string>(context, "SELECT coalesce(current_setting('app.tenant_id', true), '')")).ShouldBeEmpty();
            (await ScalarAsync<long>(context, "SELECT count(*) FROM basedata.probe")).ShouldBe(0);

            await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
            (await ScalarAsync<int>(context, "SELECT pg_backend_pid()")).ShouldBe(pidA);
            (await ScalarAsync<string>(context, "SELECT current_setting('app.tenant_id')")).ShouldBe(tenantB.ToString());
            (await ScalarAsync<long>(context, "SELECT count(*) FROM basedata.probe")).ShouldBe(0);
            (await context.Probes.CountAsync(CancellationToken)).ShouldBe(0);
        }
    }

    [Fact]
    public async Task SaveChanges_WithoutTenant_Throws()
    {
        await using var scope = fixture.CreateScope(tenantId: null);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        context.Probes.Add(new Probe { Name = "orphan" });

        await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task SaveChanges_ChangingTenantId_Throws()
    {
        var probe = await InsertAsync(Guid.CreateVersion7(), "a");

        await using var scope = fixture.CreateScope(probe.TenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        var loaded = await context.ExecuteInTransactionAsync(
            token => context.Probes.SingleAsync(item => item.Id == probe.Id, token), CancellationToken);
        context.Entry(loaded).Property(item => item.TenantId).CurrentValue = Guid.CreateVersion7();

        await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task SaveChanges_DeletingAttachedEntityOfAnotherTenant_Throws()
    {
        var victim = await InsertAsync(Guid.CreateVersion7(), "victim");

        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        context.Probes.Remove(victim);

        await Should.ThrowAsync<InvalidOperationException>(() => context.SaveChangesAsync(CancellationToken));
    }

    private async Task<Probe> InsertAsync(Guid tenantId, string name)
    {
        var probe = new Probe { Name = name };
        await using var scope = fixture.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        context.Probes.Add(probe);
        await context.SaveChangesAsync(CancellationToken);
        return probe;
    }

    /// <summary>以平台角色（BYPASSRLS）读，用来核对实际落库的数据。</summary>
    private async Task<T> PlatformScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    private static async Task<DbCommand> CreateCommandAsync(DbContext context, string sql)
    {
        // 与 Dapper 相同的用法：共用 EF 的连接与当前事务
        await context.Database.OpenConnectionAsync(CancellationToken);
        var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        return command;
    }

    private static async Task<T> ScalarAsync<T>(DbContext context, string sql)
    {
        await using var command = await CreateCommandAsync(context, sql);
        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    private static async Task<int> ExecuteAsync(DbContext context, string sql)
    {
        await using var command = await CreateCommandAsync(context, sql);
        return await command.ExecuteNonQueryAsync(CancellationToken);
    }

    private static async Task<List<T>> QueryListAsync<T>(DbContext context, string sql)
    {
        await using var command = await CreateCommandAsync(context, sql);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        var result = new List<T>();
        while (await reader.ReadAsync(CancellationToken))
        {
            result.Add(reader.GetFieldValue<T>(0));
        }

        return result;
    }
}
