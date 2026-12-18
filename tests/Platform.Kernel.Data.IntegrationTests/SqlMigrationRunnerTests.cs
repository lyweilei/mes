using Npgsql;
using Platform.Kernel.Data.Migrations;
using Platform.Testing;

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>迁移执行器（ADR 0088）：顺序执行、事务回滚、基线、篡改与缺失检出。每个用例用独立数据库。</summary>
public class SqlMigrationRunnerTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly List<string> _databases = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <summary>删掉用例建的库：它们归 erp_owner 所有，不删会让后面重建角色的脚本失败。</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var name in _databases)
        {
            await MesPostgresDatabase.ExecuteAsync(fixture.SuperuserConnectionString, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)", CancellationToken.None);
        }

        GC.SuppressFinalize(this);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static SqlMigrationScript Script(string id, string sql) => SqlMigrationScript.Create(id, sql);

    [Fact]
    public async Task ApplyPending_RunsInOrder_AndSkipsAppliedOnes()
    {
        var connection = await CreateDatabaseAsync();
        var runner = new SqlMigrationRunner(connection);
        var first = Script("20261218000000_create_t", "CREATE TABLE t (id int);");
        var second = Script("20261218000001_add_row", "INSERT INTO t VALUES (1);");

        (await runner.ApplyPendingAsync([first, second], CancellationToken)).ShouldBe([first.Id, second.Id]);
        (await runner.ApplyPendingAsync([first, second], CancellationToken)).ShouldBeEmpty();

        var third = Script("20261218000002_add_row_again", "INSERT INTO t VALUES (2);");
        (await runner.ApplyPendingAsync([first, second, third], CancellationToken)).ShouldBe([third.Id]);
        (await ScalarAsync(connection, "SELECT count(*) FROM t")).ShouldBe(2L);
    }

    [Fact]
    public async Task ApplyPending_FailedScript_RollsBackItself_AndStopsLaterOnes()
    {
        var connection = await CreateDatabaseAsync();
        var runner = new SqlMigrationRunner(connection);
        var ok = Script("20261218000000_create_t", "CREATE TABLE t (id int);");
        var broken = Script("20261218000001_broken", "INSERT INTO t VALUES (1); SELECT 1/0;");
        var later = Script("20261218000002_later", "INSERT INTO t VALUES (9);");

        await Should.ThrowAsync<PostgresException>(() => runner.ApplyPendingAsync([ok, broken, later], CancellationToken));

        (await ScalarAsync(connection, "SELECT count(*) FROM t")).ShouldBe(0L);
        (await ScalarAsync(connection, "SELECT string_agg(id, ',') FROM public.sql_migration_history")).ShouldBe(ok.Id);
    }

    [Fact]
    public async Task ApplyPending_ChangedAppliedScript_IsRejected()
    {
        var connection = await CreateDatabaseAsync();
        var runner = new SqlMigrationRunner(connection);
        await runner.ApplyPendingAsync([Script("20261218000000_a", "CREATE TABLE t (id int);")], CancellationToken);

        var error = await Should.ThrowAsync<InvalidOperationException>(
            () => runner.ApplyPendingAsync([Script("20261218000000_a", "CREATE TABLE t (id bigint);")], CancellationToken));

        error.Message.ShouldContain("校验和");
    }

    [Fact]
    public async Task ApplyPending_AppliedScriptMissingFromDirectory_IsRejected()
    {
        var connection = await CreateDatabaseAsync();
        var runner = new SqlMigrationRunner(connection);
        await runner.ApplyPendingAsync([Script("20261218000000_a", "CREATE TABLE t (id int);")], CancellationToken);

        await Should.ThrowAsync<InvalidOperationException>(() => runner.ApplyPendingAsync([], CancellationToken));
    }

    [Fact]
    public async Task Baseline_RecordsWithoutExecuting_ThenOnlyNewScriptsRun()
    {
        var connection = await CreateDatabaseAsync();
        var runner = new SqlMigrationRunner(connection);
        var old = Script("20261218000000_would_fail_on_new_db", "ALTER TABLE missing ADD COLUMN x int;");

        (await runner.BaselineAsync([old], CancellationToken)).ShouldBe([old.Id]);
        (await runner.ApplyPendingAsync([old], CancellationToken)).ShouldBeEmpty();

        var next = Script("20261219000000_next", "CREATE TABLE t (id int);");
        (await runner.ApplyPendingAsync([old, next], CancellationToken)).ShouldBe([next.Id]);
    }

    [Fact]
    public async Task ApplyPending_ConcurrentRunners_ExecuteEachScriptOnce()
    {
        var connection = await CreateDatabaseAsync();
        var scripts = new[]
        {
            Script("20261218000000_create_t", "CREATE TABLE t (id int);"),
            Script("20261218000001_add_row", "INSERT INTO t VALUES (1);"),
        };

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => new SqlMigrationRunner(connection).ApplyPendingAsync(scripts, CancellationToken)));

        results.Sum(applied => applied.Count).ShouldBe(2);
        (await ScalarAsync(connection, "SELECT count(*) FROM t")).ShouldBe(1L);
    }

    /// <summary>新建一个由 erp_owner 持有的空数据库，返回 erp_owner 的连接串。</summary>
    private async Task<string> CreateDatabaseAsync()
    {
        var name = "mig_" + Guid.CreateVersion7().ToString("N");
        _databases.Add(name);
        await MesPostgresDatabase.ExecuteAsync(fixture.SuperuserConnectionString, $"CREATE DATABASE {name} OWNER erp_owner", CancellationToken);
        return new NpgsqlConnectionStringBuilder(fixture.OwnerConnectionString) { Database = name, Pooling = false }.ConnectionString;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(CancellationToken);
    }
}
