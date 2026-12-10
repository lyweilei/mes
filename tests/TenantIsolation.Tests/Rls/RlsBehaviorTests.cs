using Npgsql;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests.Rls;

/// <summary>
/// QA-002 RLS 专项（方案 §3.3）：只用应用角色 <c>erp_app</c> 的手写 SQL，不经过 EF 过滤器与内核拦截器，
/// 验证数据库这一层在「开发者忘了过滤」「过滤器被绕过」「连接被复用」时依然守得住。每个用例使用新的租户 ID。
/// </summary>
public class RlsBehaviorTests(IsolationHostFixture fixture)
{
    private const string Table = RlsSql.ProbeTable;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PooledConnection_ServingTwoTenantsInTurn_EachSeesOnlyOwnRows()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantA, "a1", "a2");
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantB, "b1");

        // 池中只有一条物理连接：第二个租户必然拿到第一个租户用过的连接
        await using var dataSource = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(fixture.Database.AppConnectionString) { MaxPoolSize = 1 }.ConnectionString);

        int backendA;
        await using (var connection = await dataSource.OpenConnectionAsync(CancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(CancellationToken))
        {
            await RlsSql.SetTenantAsync(connection, transaction, tenantA);
            backendA = await RlsSql.ScalarAsync<int>(connection, transaction, "SELECT pg_backend_pid()");
            (await RlsSql.ListAsync<string>(connection, transaction, $"SELECT name FROM {Table} ORDER BY name")).ShouldBe(["a1", "a2"]);
            await transaction.CommitAsync(CancellationToken);
        }

        await using (var connection = await dataSource.OpenConnectionAsync(CancellationToken))
        {
            (await RlsSql.ScalarAsync<int>(connection, null, "SELECT pg_backend_pid()")).ShouldBe(backendA, "应复用同一条物理连接");

            // 事务外：上一个租户的事务级变量已失效，查询不报错、看不到任何行
            (await RlsSql.ScalarAsync<string>(connection, null, "SELECT coalesce(current_setting('app.tenant_id', true), '')")).ShouldBeEmpty();
            (await RlsSql.ScalarAsync<long>(connection, null, $"SELECT count(*) FROM {Table}")).ShouldBe(0);

            await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
            await RlsSql.SetTenantAsync(connection, transaction, tenantB);
            (await RlsSql.ListAsync<string>(connection, transaction, $"SELECT name FROM {Table}")).ShouldBe(["b1"]);
        }
    }

    [Fact]
    public async Task PooledConnection_AfterRollback_TenantVariableIsCleared()
    {
        var tenantA = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantA, "a1");
        await using var dataSource = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(fixture.Database.AppConnectionString) { MaxPoolSize = 1 }.ConnectionString);

        await using (var connection = await dataSource.OpenConnectionAsync(CancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(CancellationToken))
        {
            await RlsSql.SetTenantAsync(connection, transaction, tenantA);
            await transaction.RollbackAsync(CancellationToken);
        }

        await using (var connection = await dataSource.OpenConnectionAsync(CancellationToken))
        {
            (await RlsSql.ScalarAsync<long>(connection, null, $"SELECT count(*) FROM {Table}")).ShouldBe(0);
        }
    }

    [Fact]
    public async Task VariableNotSet_SelectReturnsNoRows()
    {
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, Guid.CreateVersion7(), "x");
        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);

        (await RlsSql.ScalarAsync<long>(connection, transaction, $"SELECT count(*) FROM {Table}")).ShouldBe(0);
    }

    [Fact]
    public async Task VariableNotSet_InsertIsRejected()
    {
        await using var connection = await OpenAppConnectionAsync();

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ExecuteAsync(
            connection, null, $"INSERT INTO {Table} (id, tenant_id, name) VALUES (@id, @tenant_id, 'x')",
            ("id", Guid.CreateVersion7()), ("tenant_id", Guid.CreateVersion7())));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task VariableWithInvalidValue_QueryFailsInsteadOfMatching()
    {
        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', 'not-a-uuid', true)");

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ScalarAsync<long>(connection, transaction, $"SELECT count(*) FROM {Table}"));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InvalidTextRepresentation);
    }

    [Theory]
    [InlineData("SELECT tenant_id FROM {table} WHERE tenant_id = @other")]
    [InlineData("SELECT tenant_id FROM {table} WHERE true OR tenant_id = @other")]
    [InlineData("SELECT tenant_id FROM (SELECT * FROM {table} UNION ALL SELECT * FROM {table} WHERE tenant_id = @other) t")]
    [InlineData("WITH t AS (SELECT * FROM {table}) SELECT tenant_id FROM t")]
    [InlineData("SELECT b.tenant_id FROM {table} a JOIN {table} b ON b.tenant_id = @other OR true")]
    [InlineData("SELECT tenant_id FROM {table} WHERE id IN (SELECT id FROM {table} WHERE tenant_id = @other)")]
    public async Task HandWrittenSql_TargetingAnotherTenant_ReturnsOnlyOwnRows(string sql)
    {
        // 模拟手写 SQL 忘了过滤、甚至故意指定其他租户：RLS 仍只放行本租户的行
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantA, "a1");
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantB, "b1", "b2");

        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.SetTenantAsync(connection, transaction, tenantA);

        var tenants = await RlsSql.ListAsync<Guid>(connection, transaction, sql.Replace("{table}", Table, StringComparison.Ordinal), ("other", tenantB));

        tenants.ShouldNotContain(tenantB);
        tenants.ShouldAllBe(tenant => tenant == tenantA);
        (await RlsSql.ListAsync<Guid>(connection, transaction, $"SELECT tenant_id FROM {Table}")).ShouldBe([tenantA], "正向对照：本租户的行应可见");
    }

    [Fact]
    public async Task HandWrittenSql_UpdateAndDeleteOfAnotherTenant_AffectNoRows()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantB, "victim");

        await using (var connection = await OpenAppConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync(CancellationToken))
        {
            await RlsSql.SetTenantAsync(connection, transaction, tenantA);
            (await RlsSql.ExecuteAsync(connection, transaction, $"UPDATE {Table} SET name = 'hacked' WHERE tenant_id = @other", ("other", tenantB))).ShouldBe(0);
            (await RlsSql.ExecuteAsync(connection, transaction, $"DELETE FROM {Table} WHERE tenant_id = @other", ("other", tenantB))).ShouldBe(0);
            await transaction.CommitAsync(CancellationToken);
        }

        await using var platform = new NpgsqlConnection(fixture.Database.PlatformConnectionString);
        await platform.OpenAsync(CancellationToken);
        (await RlsSql.ListAsync<string>(platform, null, $"SELECT name FROM {Table} WHERE tenant_id = @tenant", ("tenant", tenantB))).ShouldBe(["victim"]);
    }

    [Fact]
    public async Task HandWrittenSql_InsertForAnotherTenant_IsRejected()
    {
        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.SetTenantAsync(connection, transaction, Guid.CreateVersion7());

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ExecuteAsync(
            connection, transaction, $"INSERT INTO {Table} (id, tenant_id, name) VALUES (@id, @other, 'x')",
            ("id", Guid.CreateVersion7()), ("other", Guid.CreateVersion7())));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task HandWrittenSql_MovingOwnRowToAnotherTenant_IsRejected()
    {
        // WITH CHECK 同样约束 UPDATE 后的新行：不能把自己的数据「送给」其他租户
        var tenantA = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantA, "mine");

        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.SetTenantAsync(connection, transaction, tenantA);

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ExecuteAsync(
            connection, transaction, $"UPDATE {Table} SET tenant_id = @other", ("other", Guid.CreateVersion7())));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task AppRole_TurningRowSecurityOff_FailsInsteadOfBypassing()
    {
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, Guid.CreateVersion7(), "x");
        await using var connection = await OpenAppConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.ExecuteAsync(connection, transaction, "SET LOCAL row_security = off");

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ScalarAsync<long>(connection, transaction, $"SELECT count(*) FROM {Table}"));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Theory]
    [InlineData("ALTER TABLE {table} DISABLE ROW LEVEL SECURITY")]
    [InlineData("ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY")]
    [InlineData("DROP POLICY tenant_isolation ON {table}")]
    [InlineData("CREATE POLICY allow_all ON {table} USING (true)")]
    public async Task AppRole_CannotWeakenPolicy(string sql)
    {
        await using var connection = await OpenAppConnectionAsync();

        var exception = await Should.ThrowAsync<PostgresException>(() =>
            RlsSql.ExecuteAsync(connection, null, sql.Replace("{table}", Table, StringComparison.Ordinal)));

        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact]
    public async Task ReadonlyRole_IsRestrictedToo()
    {
        var tenantA = Guid.CreateVersion7();
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, tenantA, "a1");
        await RlsSql.SeedAsync(fixture.Database.PlatformConnectionString, Guid.CreateVersion7(), "b1");

        await using var connection = new NpgsqlConnection(fixture.Database.ReadonlyConnectionString);
        await connection.OpenAsync(CancellationToken);
        (await RlsSql.ScalarAsync<long>(connection, null, $"SELECT count(*) FROM {Table}")).ShouldBe(0);

        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.SetTenantAsync(connection, transaction, tenantA);
        (await RlsSql.ListAsync<string>(connection, transaction, $"SELECT name FROM {Table}")).ShouldBe(["a1"]);

        var exception = await Should.ThrowAsync<PostgresException>(() => RlsSql.ExecuteAsync(connection, transaction, $"DELETE FROM {Table}"));
        exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    private async Task<NpgsqlConnection> OpenAppConnectionAsync()
    {
        var connection = new NpgsqlConnection(fixture.Database.AppConnectionString);
        await connection.OpenAsync(CancellationToken);
        return connection;
    }
}
