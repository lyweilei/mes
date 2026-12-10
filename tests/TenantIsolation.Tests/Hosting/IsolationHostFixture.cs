using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data;
using Platform.Kernel.Modularity;
using Platform.Testing;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

[assembly: AssemblyFixture(typeof(TenantIsolation.Tests.Hosting.IsolationHostFixture))]

namespace TenantIsolation.Tests.Hosting;

/// <summary>
/// 真实宿主（<c>Platform.Host</c> 的 <c>Program</c>，含全部业务模块与本程序集的探针模块）+ 按
/// <c>deploy/postgres/init</c> 初始化的 PostgreSQL。宿主中注册的每个 <see cref="TenantDbContext"/> 都在此建表（RLS 由迁移生成器追加）。
/// </summary>
public sealed class IsolationHostFixture : IAsyncLifetime
{
    private IsolationWebApplicationFactory? _factory;

    public MesPostgresDatabase Database { get; } = new();

    public IServiceProvider Services => Factory.Services;

    /// <summary>宿主装配的模块代码 + 内核 schema，即所有租户 schema。</summary>
    public IReadOnlyList<string> TenantSchemas =>
        [.. Factory.Services.GetRequiredService<AppModuleCatalog>().Modules.Select(module => module.Code).Append("kernel").Distinct().Order(StringComparer.Ordinal)];

    private IsolationWebApplicationFactory Factory => _factory ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);

        // 测试模块的 schema 按初始化脚本的方式建立；真实模块的 schema 由脚本本身建立
        await Database.CreateTenantSchemaAsync(ProbeModule.ModuleCode, cancellationToken);

        _factory = new IsolationWebApplicationFactory(Database);
        await CreateTenantTablesAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    /// <summary>以给定租户（和用户）身份调用宿主的客户端。</summary>
    public TenantClient CreateClient(Guid tenantId, Guid? userId = null)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.TenantHeader, tenantId.ToString());
        var user = userId ?? Guid.CreateVersion7();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, user.ToString());
        return new TenantClient(tenantId, user, client);
    }

    /// <summary>为宿主中注册的每个租户上下文建表。迁移执行器就绪后改为执行迁移（BE-008）。</summary>
    private async Task CreateTenantTablesAsync(CancellationToken cancellationToken)
    {
        // 先建好宿主：WebApplicationFactory 惰性构建，ConfigureTestServices 此时才记录租户上下文类型
        var services = Factory.Services;
        if (Factory.TenantDbContextTypes.Count == 0)
        {
            throw new InvalidOperationException("宿主中没有发现任何 TenantDbContext，测试数据库无法建表。");
        }

        foreach (var contextType in Factory.TenantDbContextTypes)
        {
            string script;
            await using (var scope = services.CreateAsyncScope())
            {
                var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
                script = context.Database.GenerateCreateScript();
            }

            await Database.ExecuteAsOwnerAsync(script, cancellationToken);
        }
    }

    private sealed class IsolationWebApplicationFactory(MesPostgresDatabase database) : WebApplicationFactory<Program>
    {
        public IReadOnlyList<Type> TenantDbContextTypes { get; private set; } = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:App", database.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Platform", database.PlatformConnectionString);

            builder.ConfigureTestServices(services =>
            {
                TenantDbContextTypes = [.. services
                    .Select(descriptor => descriptor.ServiceType)
                    .Where(type => type.IsSubclassOf(typeof(TenantDbContext)))
                    .Distinct()];

                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddTransient<IStartupFilter, AuthenticationFirstStartupFilter>();
            });
        }
    }

    /// <summary>认证放在管道最前（早于租户上下文中间件），与 BE-006 接入后的生产管道一致。</summary>
    private sealed class AuthenticationFirstStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseAuthentication();
            next(app);
        };
    }
}
