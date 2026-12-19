using System.Diagnostics;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Platform.Testing;

/// <summary>
/// 一次性的 PostgreSQL 16（Testcontainers），用仓库中的 <c>deploy/postgres/init</c> 脚本（按文件名顺序全部执行）建立
/// <c>erp_owner</c> / <c>erp_app</c> / <c>erp_platform</c> / <c>erp_readonly</c> 四个角色与 <c>platform</c> / <c>kernel</c> / <c>basedata</c> schema。
/// </summary>
public sealed class MesPostgresDatabase : IAsyncDisposable
{
    /// <summary>业务库名。</summary>
    public const string DatabaseName = "erp";

    private const string SuperuserPassword = "postgres_test";
    private const string OwnerPassword = "owner_test";
    private const string AppPassword = "app_test";
    private const string PlatformPassword = "platform_test";
    private const string ReadonlyPassword = "readonly_test";

    private const string InitScriptPrefix = "PostgresInit.";

    private readonly PostgreSqlContainer _container = CreateContainer();

    /// <summary>应用角色：非表属主、受 RLS 约束。</summary>
    public string AppConnectionString => ConnectionString("erp_app", AppPassword);

    /// <summary>平台角色：BYPASSRLS，只供 <c>SystemDbContext</c>。</summary>
    public string PlatformConnectionString => ConnectionString("erp_platform", PlatformPassword);

    /// <summary>迁移角色：表属主。</summary>
    public string OwnerConnectionString => ConnectionString("erp_owner", OwnerPassword);

    /// <summary>运维只读角色：受 RLS 约束。</summary>
    public string ReadonlyConnectionString => ConnectionString("erp_readonly", ReadonlyPassword);

    /// <summary>超级用户（只用于测试准备，如为测试模块建 schema）。</summary>
    public string SuperuserConnectionString => ConnectionString("postgres", SuperuserPassword);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _container.StartAsync(cancellationToken);
        await WaitForDatabaseAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>执行一段 SQL。</summary>
    public static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>以迁移角色（表属主）执行 SQL，如 EF 生成的建表脚本。</summary>
    public Task ExecuteAsOwnerAsync(string sql, CancellationToken cancellationToken) =>
        ExecuteAsync(OwnerConnectionString, sql, cancellationToken);

    /// <summary>
    /// 为测试用模块建 schema，授权方式与初始化脚本对租户 schema 的处理完全一致（新增业务模块时脚本里追加的就是这几行）。
    /// </summary>
    public Task CreateTenantSchemaAsync(string schema, CancellationToken cancellationToken)
    {
        var quoted = "\"" + schema.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return ExecuteAsync(
            SuperuserConnectionString,
            $"""
             CREATE SCHEMA IF NOT EXISTS {quoted} AUTHORIZATION erp_owner;
             GRANT USAGE ON SCHEMA {quoted} TO erp_app, erp_platform, erp_readonly;
             ALTER DEFAULT PRIVILEGES FOR ROLE erp_owner IN SCHEMA {quoted}
               GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;
             """,
            cancellationToken);
    }

    private string ConnectionString(string username, string password) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = DatabaseName,
            Username = username,
            Password = password,
        }.ConnectionString;

    /// <summary>容器按文件名顺序执行 <c>deploy/postgres/init</c> 下的全部脚本，与本地开发环境一致。</summary>
    private static PostgreSqlContainer CreateContainer()
    {
        var builder = new PostgreSqlBuilder("postgres:16-alpine")
            .WithUsername("postgres")
            .WithPassword(SuperuserPassword)
            .WithDatabase("postgres")
            .WithEnvironment("ERP_DB", DatabaseName)
            .WithEnvironment("ERP_OWNER_PASSWORD", OwnerPassword)
            .WithEnvironment("ERP_APP_PASSWORD", AppPassword)
            .WithEnvironment("ERP_PLATFORM_PASSWORD", PlatformPassword)
            .WithEnvironment("ERP_READONLY_PASSWORD", ReadonlyPassword);

        // 压测（QA-403）需要比 PostgreSQL 默认的 100 更多的连接：MES_PG_MAX_CONNECTIONS 调大服务端上限；常规测试不设
        if (int.TryParse(Environment.GetEnvironmentVariable("MES_PG_MAX_CONNECTIONS"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var maxConnections) && maxConnections > 0)
        {
            builder = builder.WithCommand("-c", "max_connections=" + maxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var scripts = typeof(MesPostgresDatabase).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(InitScriptPrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (scripts.Count == 0)
        {
            throw new InvalidOperationException("找不到嵌入的数据库初始化脚本。");
        }

        foreach (var name in scripts)
        {
            builder = builder.WithResourceMapping(
                ReadResource(name),
                FilePath.Of("/docker-entrypoint-initdb.d/" + name[InitScriptPrefix.Length..]),
                fileMode: UnixFileModes.UserRead | UnixFileModes.UserWrite | UnixFileModes.UserExecute | UnixFileModes.GroupRead | UnixFileModes.OtherRead);
        }

        return builder.Build();
    }

    private static byte[] ReadResource(string name)
    {
        using var stream = typeof(MesPostgresDatabase).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"找不到嵌入的资源 {name}。");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>初始化脚本执行期间 postgres 只监听本地套接字；等到能以应用角色连上业务库为止。</summary>
    private async Task WaitForDatabaseAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(AppConnectionString);
                await connection.OpenAsync(cancellationToken);
                return;
            }
            catch (NpgsqlException) when (stopwatch.Elapsed < TimeSpan.FromSeconds(60))
            {
                await Task.Delay(500, cancellationToken);
            }
        }
    }
}
