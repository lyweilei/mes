using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.MultiTenancy;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Platform.Kernel.Data.IntegrationTests.PostgresFixture))]

namespace Platform.Kernel.Data.IntegrationTests;

/// <summary>
/// 启动按 <c>deploy/postgres/init</c> 初始化的 PostgreSQL（<see cref="MesPostgresDatabase"/>），
/// 再以 <c>erp_owner</c>（迁移角色）执行 <see cref="ProbeDbContext"/> 的建表脚本——RLS 由迁移生成器自动追加。
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly MesPostgresDatabase _database = new();

    private ServiceProvider? _services;

    public string AppConnectionString => _database.AppConnectionString;

    public string OwnerConnectionString => _database.OwnerConnectionString;

    public string SuperuserConnectionString => _database.SuperuserConnectionString;

    public string PlatformConnectionString => _database.PlatformConnectionString;

    /// <summary>与宿主相同方式装配的服务：<c>AddKernelData</c> + <c>AddTenantDbContext</c>。</summary>
    public IServiceProvider Services => _services ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync(TestContext.Current.CancellationToken);

        _services = BuildServices(AppConnectionString);
        await CreateSchemaAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _database.DisposeAsync();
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

    private async Task CreateSchemaAsync()
    {
        string script;
        await using (var scope = CreateScope(tenantId: null))
        {
            script = scope.ServiceProvider.GetRequiredService<ProbeDbContext>().Database.GenerateCreateScript();
        }

        // 以迁移角色（表属主）建表，应用角色因此不是属主（方案 §3.3 第三条）
        await _database.ExecuteAsOwnerAsync(script, TestContext.Current.CancellationToken);
    }
}
