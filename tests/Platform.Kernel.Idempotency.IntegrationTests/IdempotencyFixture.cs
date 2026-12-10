using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Kernel.Data;
using Platform.Kernel.Idempotency.Persistence;
using Platform.Kernel.MultiTenancy;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Platform.Kernel.Idempotency.IntegrationTests.IdempotencyFixture))]

namespace Platform.Kernel.Idempotency.IntegrationTests;

/// <summary>
/// 按宿主方式装配（<c>AddKernelData</c> + <c>AddKernelIdempotency</c>），时间可控（<see cref="FakeTimeProvider"/>），
/// 以 <c>erp_owner</c> 执行 <c>kernel.idempotent_request</c> 的建表脚本（RLS 由内核迁移生成器追加）。
/// </summary>
public sealed class IdempotencyFixture : IAsyncLifetime
{
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private readonly MesPostgresDatabase _database = new();
    private ServiceProvider? _services;

    /// <summary>所有用例共用的时钟；用例只向前拨动，并且每个用例用新租户，互不影响。</summary>
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));

    public MesPostgresDatabase Database => _database;

    private IServiceProvider Services => _services ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _database.StartAsync(cancellationToken);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:App"] = _database.AppConnectionString,
                ["ConnectionStrings:Platform"] = _database.PlatformConnectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Time);
        services.AddKernelData(configuration);
        services.AddKernelIdempotency(options =>
        {
            options.LeaseDuration = Lease;
            options.Retention = Retention;
        });
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        string script;
        await using (var scope = _services.CreateAsyncScope())
        {
            script = scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>().Database.GenerateCreateScript();
        }

        await _database.ExecuteAsOwnerAsync(script, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _database.DisposeAsync();
    }

    /// <summary>以给定租户开作用域（与令牌解析中间件相同的方式初始化租户上下文）。</summary>
    public AsyncServiceScope CreateScope(Guid? tenantId, Guid? userId = null)
    {
        var scope = Services.CreateAsyncScope();
        if (tenantId is { } id)
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(id, userId);
        }

        return scope;
    }
}
