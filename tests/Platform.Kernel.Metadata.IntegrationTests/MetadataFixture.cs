using System.Text.Json.Nodes;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.AuditLog;
using Platform.Kernel.AuditLog.Persistence;
using Platform.Kernel.Data;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Platform.Kernel.Metadata.IntegrationTests.MetadataFixture))]

namespace Platform.Kernel.Metadata.IntegrationTests;

/// <summary>
/// 按宿主方式装配（<c>AddKernelData</c> + <c>AddAppModules</c> + <c>AddKernelMetadata</c>）一个带可扩展业务对象的测试模块，
/// 以 <c>erp_owner</c> 执行元数据上下文与测试模块上下文的建表脚本（RLS、ext 列与 GIN 索引都由内核生成）。
/// </summary>
public sealed class MetadataFixture : IAsyncLifetime
{
    private readonly MesPostgresDatabase _database = new();
    private ServiceProvider? _services;

    public IServiceProvider Services => _services ?? throw new InvalidOperationException("夹具尚未初始化。");

    public string OwnerConnectionString => _database.OwnerConnectionString;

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
        services.AddKernelData(configuration);
        services.AddAppModules(configuration, AppModuleCatalog.FromModules([new GadgetModule()]));
        services.AddKernelMetadata();
        services.AddKernelAuditLog();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        foreach (var contextType in new[] { typeof(MetadataDbContext), typeof(GadgetDbContext), typeof(AuditLogDbContext) })
        {
            string script;
            await using (var scope = _services.CreateAsyncScope())
            {
                script = ((DbContext)scope.ServiceProvider.GetRequiredService(contextType)).Database.GenerateCreateScript();
            }

            await _database.ExecuteAsOwnerAsync(script, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _database.DisposeAsync();
    }

    /// <summary>以给定租户与用户开作用域（与令牌解析中间件相同的方式初始化租户上下文）。</summary>
    public AsyncServiceScope CreateScope(Guid tenantId, Guid? userId)
    {
        var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, userId);
        return scope;
    }
}

/// <summary>测试模块：一个可扩展业务对象，表落在 basedata schema（<c>erp_app</c> 有默认 DML 授权）。</summary>
public sealed class GadgetModule : IAppModule
{
    public const string ObjectCode = "basedata.gadget";

    public string Code => "basedata";

    public IEnumerable<PermissionDefinition> Permissions => [];

    public IEnumerable<MenuDefinition> Menus => [];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects =>
    [
        new BusinessObjectDefinition(ObjectCode, "basedata.gadget")
        {
            SystemFields =
            [
                new SystemFieldDefinition("code", FieldType.Text) { Required = true, Filterable = true },
                new SystemFieldDefinition("name", FieldType.Text) { Required = true },
            ],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddTenantDbContext<GadgetDbContext>("basedata");

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
    }

    public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class Gadget : ITenantOwned, IExtensible
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; private set; }

    public required string Code { get; set; }

    public JsonObject Ext { get; private set; } = new();
}

public sealed class GadgetDbContext(DbContextOptions<GadgetDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public override string Schema => "basedata";

    public DbSet<Gadget> Gadgets => Set<Gadget>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Gadget>(entity => entity.HasIndex(gadget => new { gadget.TenantId, gadget.Code }).IsUnique());
}
