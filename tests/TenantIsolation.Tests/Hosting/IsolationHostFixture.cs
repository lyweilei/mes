using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;
using Platform.Testing;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

[assembly: AssemblyFixture(typeof(TenantIsolation.Tests.Hosting.IsolationHostFixture))]

namespace TenantIsolation.Tests.Hosting;

/// <summary>
/// 真实宿主（<c>Platform.Host</c> 的 <c>Program</c>，含全部业务模块与本程序集的探针模块）+ 按
/// <c>deploy/postgres/init</c> 初始化的 PostgreSQL。宿主中注册的每个租户上下文都在此建表（RLS 由迁移生成器追加）。
/// </summary>
public sealed class IsolationHostFixture : IAsyncLifetime
{
    private MesHostFactory<Program>? _factory;

    public MesPostgresDatabase Database { get; } = new();

    public IServiceProvider Services => Factory.Services;

    /// <summary>宿主装配的模块代码 + 内核 schema，即所有租户 schema。</summary>
    public IReadOnlyList<string> TenantSchemas =>
        [.. Factory.Services.GetRequiredService<AppModuleCatalog>().Modules.Select(module => module.Code).Append("kernel").Distinct().Order(StringComparer.Ordinal)];

    private MesHostFactory<Program> Factory => _factory ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);

        // 测试模块的 schema 按初始化脚本的方式建立；真实模块的 schema 由脚本本身建立
        await Database.CreateTenantSchemaAsync(ProbeModule.ModuleCode, cancellationToken);

        _factory = new MesHostFactory<Program>(Database);
        await _factory.CreateTenantTablesAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    /// <summary>宿主的内存测试服务器的消息处理器（不带任何身份头）。</summary>
    public HttpMessageHandler CreateHandler() => Factory.Server.CreateHandler();

    /// <summary>以给定租户与用户身份连接实时推送（长轮询传输，经测试服务器，不起真实端口）。</summary>
    public HubConnection CreateHubConnection(Guid tenantId, Guid userId, TimeSpan? tokenLifetime = null) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(Factory.Server.BaseAddress, "/api/kernel/messages/hub"), options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.Headers[Platform.Testing.TestAuthHandler.TenantHeader] = tenantId.ToString();
                options.Headers[Platform.Testing.TestAuthHandler.UserHeader] = userId.ToString();
                if (tokenLifetime is { } lifetime)
                {
                    options.Headers[Platform.Testing.TestAuthHandler.ExpiresInHeader] = lifetime.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            })
            .Build();

    /// <summary>以给定租户（和用户）身份调用宿主的客户端。</summary>
    public TenantClient CreateClient(Guid tenantId, Guid? userId = null, bool enforcePermissions = false)
    {
        var user = userId ?? Guid.CreateVersion7();
        return new TenantClient(tenantId, user, Factory.CreateTenantClient(tenantId, user, enforcePermissions));
    }
}
