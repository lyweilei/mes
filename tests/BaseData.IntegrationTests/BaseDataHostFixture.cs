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

    /// <summary>以给定租户与用户调用宿主；默认新租户、新用户。</summary>
    public HttpClient CreateClient(Guid? tenantId = null, Guid? userId = null, bool withUser = true) =>
        Factory.CreateTenantClient(tenantId ?? Guid.CreateVersion7(), withUser ? userId ?? Guid.CreateVersion7() : null);
}
