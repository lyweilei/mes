using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Platform.TenantManagement.IntegrationTests.TenantHostFixture))]

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>真实宿主 + 按 <c>deploy/postgres/init</c> 初始化的 PostgreSQL；配置包导入换成可控的假实现，便于演练「某一步失败后重试」。</summary>
public sealed class TenantHostFixture : IAsyncLifetime
{
    private WebApplicationFactory<Program>? _factory;
    private MesHostFactory<Program>? _host;

    public MesPostgresDatabase Database { get; } = new();

    public FakeConfigPackageApplier Packages { get; } = new();

    public IServiceProvider Services => (_factory ?? throw new InvalidOperationException("夹具尚未初始化。")).Services;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);
        _host = new MesHostFactory<Program>(Database);
        _factory = _host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // 假实现只接管演示包 demo-package；其余包代码交给真实实现（BE-406）
            var real = services.Last(descriptor => descriptor.ServiceType == typeof(ITenantConfigPackageApplier)).ImplementationType
                ?? throw new InvalidOperationException("真实的配置包导入实现未注册。");
            services.AddScoped<ITenantConfigPackageApplier>(provider =>
                new FakeConfigPackageApplier.Delegating(Packages, (ITenantConfigPackageApplier)ActivatorUtilities.CreateInstance(provider, real)));
        }));
        await _host.CreateTenantTablesAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    public HttpClient CreateOperatorClient(string role = "operator")
    {
        var client = (_factory ?? throw new InvalidOperationException("夹具尚未初始化。")).CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.OpsRoleHeader, role);
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, Guid.CreateVersion7().ToString());
        return client;
    }

    public HttpClient CreateTenantClient(Guid tenantId, Guid? userId = null)
    {
        var client = (_factory ?? throw new InvalidOperationException("夹具尚未初始化。")).CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.TenantHeader, tenantId.ToString());
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, (userId ?? Guid.CreateVersion7()).ToString());
        return client;
    }

    public HttpClient CreateAnonymousClient() => (_factory ?? throw new InvalidOperationException("夹具尚未初始化。")).CreateClient();

    /// <summary>在平台层上下文里执行（BYPASSRLS），用于直接核对或改动租户记录。</summary>
    public async Task<T> WithSystemAsync<T>(Func<SystemDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<SystemDbContext>());
    }
}

/// <summary>配置包导入的假实现：可设定「已存在的包」与「失败次数」。</summary>
public sealed class FakeConfigPackageApplier : ITenantConfigPackageApplier
{
    /// <summary>演示包交给假实现，其余代码交给真实实现。</summary>
    internal sealed class Delegating(FakeConfigPackageApplier fake, ITenantConfigPackageApplier real) : ITenantConfigPackageApplier
    {
        public Task<bool> ExistsAsync(string packageCode, CancellationToken cancellationToken) =>
            packageCode == KnownPackage ? fake.ExistsAsync(packageCode, cancellationToken) : real.ExistsAsync(packageCode, cancellationToken);

        public Task<BuildingBlocks.Errors.Result> ApplyAsync(Guid tenantId, string packageCode, CancellationToken cancellationToken) =>
            packageCode == KnownPackage ? fake.ApplyAsync(tenantId, packageCode, cancellationToken) : real.ApplyAsync(tenantId, packageCode, cancellationToken);
    }

    private int _failuresLeft;

    public const string KnownPackage = "demo-package";

    public int ApplyCount { get; private set; }

    public void FailNext(int times) => _failuresLeft = times;

    public Task<bool> ExistsAsync(string packageCode, CancellationToken cancellationToken) => Task.FromResult(packageCode == KnownPackage);

    public Task<BuildingBlocks.Errors.Result> ApplyAsync(Guid tenantId, string packageCode, CancellationToken cancellationToken)
    {
        ApplyCount++;
        if (_failuresLeft > 0)
        {
            _failuresLeft--;
            throw new InvalidOperationException("配置包导入失败（测试）");
        }

        return Task.FromResult(BuildingBlocks.Errors.Result.Ok());
    }
}
