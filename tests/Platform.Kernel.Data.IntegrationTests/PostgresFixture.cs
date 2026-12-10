using System.Diagnostics;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel.MultiTenancy;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Platform.Kernel.Data.IntegrationTests.PostgresFixture))]

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>
/// 启动 PostgreSQL 16，执行仓库中的 <c>deploy/postgres/init</c> 脚本建立四个角色与 schema，
/// 再以 <c>erp_owner</c>（迁移角色）执行 <see cref="ProbeDbContext"/> 的建表脚本——RLS 由迁移生成器自动追加。
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Database = "erp";
    private const string OwnerPassword = "owner_test";
    private const string AppPassword = "app_test";
    private const string PlatformPassword = "platform_test";
    private const string ReadonlyPassword = "readonly_test";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithUsername("postgres")
        .WithPassword("postgres_test")
        .WithDatabase("postgres")
        .WithEnvironment("ERP_DB", Database)
        .WithEnvironment("ERP_OWNER_PASSWORD", OwnerPassword)
        .WithEnvironment("ERP_APP_PASSWORD", AppPassword)
        .WithEnvironment("ERP_PLATFORM_PASSWORD", PlatformPassword)
        .WithEnvironment("ERP_READONLY_PASSWORD", ReadonlyPassword)
        .WithResourceMapping(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PostgresInit", "01-roles-and-schemas.sh")),
            FilePath.Of("/docker-entrypoint-initdb.d/01-roles-and-schemas.sh"),
            fileMode: UnixFileModes.UserRead | UnixFileModes.UserWrite | UnixFileModes.UserExecute | UnixFileModes.GroupRead | UnixFileModes.OtherRead)
        .Build();

    private ServiceProvider? _services;

    public string AppConnectionString => ConnectionString("erp_app", AppPassword);

    public string PlatformConnectionString => ConnectionString("erp_platform", PlatformPassword);

    public string OwnerConnectionString => ConnectionString("erp_owner", OwnerPassword);

    /// <summary>与宿主相同方式装配的服务：<c>AddKernelData</c> + <c>AddTenantDbContext</c>。</summary>
    public IServiceProvider Services => _services ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
        await WaitForDatabaseAsync();

        _services = BuildServices(AppConnectionString);
        await CreateSchemaAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    /// <summary>按宿主的方式装配；<paramref name="appConnectionString"/> 可覆盖应用连接（如限制连接池大小）。</summary>
    public ServiceProvider BuildServices(string appConnectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:App"] = appConnectionString,
                ["ConnectionStrings:Platform"] = PlatformConnectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddKernelData(configuration);
        services.AddTenantDbContext<ProbeDbContext>(ProbeDbContext.SchemaName);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>开一个作用域；给出租户时按令牌解析中间件的方式初始化租户上下文。</summary>
    public static AsyncServiceScope CreateScope(IServiceProvider services, Guid? tenantId)
    {
        var scope = services.CreateAsyncScope();
        if (tenantId is { } id)
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(id, userId: null);
        }

        return scope;
    }

    public AsyncServiceScope CreateScope(Guid? tenantId) => CreateScope(Services, tenantId);

    /// <summary>以迁移角色执行任意 SQL（准备数据、清理）。</summary>
    public async Task ExecuteAsOwnerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private string ConnectionString(string username, string password) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = Database,
            Username = username,
            Password = password,
        }.ConnectionString;

    /// <summary>初始化脚本执行期间 postgres 只监听本地套接字；等到能以应用角色连上目标库为止。</summary>
    private async Task WaitForDatabaseAsync()
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(AppConnectionString);
                await connection.OpenAsync(TestContext.Current.CancellationToken);
                return;
            }
            catch (NpgsqlException) when (stopwatch.Elapsed < TimeSpan.FromSeconds(60))
            {
                await Task.Delay(500, TestContext.Current.CancellationToken);
            }
        }
    }

    private async Task CreateSchemaAsync()
    {
        string script;
        await using (var scope = CreateScope(tenantId: null))
        {
            script = scope.ServiceProvider.GetRequiredService<ProbeDbContext>().Database.GenerateCreateScript();
        }

        // 以迁移角色（表属主）建表，应用角色因此不是属主（方案 §3.3 第三条）
        await ExecuteAsOwnerAsync(script);
    }
}
