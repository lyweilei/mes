using BaseData.Api;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(BaseData.IntegrationTests.BaseDataHostFixture))]

namespace BaseData.IntegrationTests;

/// <summary>真实宿主（<c>Platform.Host</c>）+ 按 <c>deploy/postgres/init</c> 初始化的 PostgreSQL，宿主中的租户上下文都已建表。</summary>
public sealed class BaseDataHostFixture : IAsyncLifetime
{
    private MesHostFactory<Program>? _factory;

    public MesPostgresDatabase Database { get; } = new();

    private MesHostFactory<Program> Factory => _factory ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);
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

    /// <summary>
    /// 以给定租户与用户调用宿主；默认新租户、新用户。默认放行一切权限（见 <see cref="TestPermissionBypass"/>），
    /// <paramref name="enforcePermissions"/> 为 <see langword="true"/> 时按该用户的角色真实计算（BE-106）。
    /// </summary>
    public HttpClient CreateClient(Guid? tenantId = null, Guid? userId = null, bool withUser = true, bool enforcePermissions = false) =>
        Factory.CreateTenantClient(tenantId ?? Guid.CreateVersion7(), withUser ? userId ?? Guid.CreateVersion7() : null, enforcePermissions);

    /// <summary>宿主的根服务提供者，用于读取端点清单等装配结果。</summary>
    public IServiceProvider Services => Factory.Services;

    /// <summary>替代对象存储的内存实现；测试用 <see cref="InMemoryObjectStorage.Put"/> 模拟浏览器直传完成。</summary>
    public InMemoryObjectStorage Storage => Factory.Storage;

    /// <summary>捕获发出的短信验证码。</summary>
    public CapturingSmsSender Sms => Factory.Sms;

    /// <summary>设定租户购买的用户数（PRD F-O03），未设定则不限制。</summary>
    public void SetUserLimit(Guid tenantId, int limit) => Factory.Entitlements.SetUserLimit(tenantId, limit);

    /// <summary>在给定租户（和用户）的上下文中解析服务并执行，用于测试内核服务（如编码生成）。</summary>
    public async Task<T> InTenantAsync<T>(Guid tenantId, Func<IServiceProvider, Task<T>> action, Guid? userId = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, userId);
        return await action(scope.ServiceProvider);
    }

    /// <summary>按租户开通的方式调用基础资料的初始化钩子（BE-402 就绪前由测试代为执行）：租户上下文设为新租户、没有用户。</summary>
    public async Task ProvisionTenantAsync(Guid tenantId, string adminPhone, CancellationToken cancellationToken)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);
        await new BaseDataModule().OnTenantProvisionedAsync(new TenantProvisionContext(tenantId, scope.ServiceProvider, adminPhone), cancellationToken);
    }
}
