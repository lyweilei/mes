using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Data;

namespace Platform.Testing;

/// <summary>
/// 真实宿主（<typeparamref name="TEntryPoint"/> 通常为 <c>Platform.Host</c> 的 <c>Program</c>）连到 <see cref="MesPostgresDatabase"/>，
/// 以 <see cref="TestAuthHandler"/> 代替 OpenIddict 令牌校验；认证 → 租户上下文的管道沿用宿主的。
/// </summary>
public sealed class MesHostFactory<TEntryPoint>(MesPostgresDatabase database) : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    /// <summary>宿主使用的额度来源（替换默认的读配置实现）：测试里按租户设定购买的用户数。</summary>
    public TestTenantEntitlements Entitlements { get; } = new();

    /// <summary>宿主中注册的全部租户上下文（宿主构建后才有值）。</summary>
    /// <summary>替代对象存储的内存实现，测试用 <see cref="InMemoryObjectStorage.Put"/> 模拟直传完成。</summary>
    public InMemoryObjectStorage Storage { get; } = new();

    /// <summary>替代短信服务商的捕获实现，测试从这里取验证码（登录、换绑手机号）。</summary>
    public CapturingSmsSender Sms { get; } = new();

    public IReadOnlyList<Type> TenantDbContextTypes { get; private set; } = [];

    /// <summary>以给定租户与用户调用宿主的客户端；<paramref name="userId"/> 为 <see langword="null"/> 时只有租户、没有用户。</summary>
    /// <param name="tenantId">租户。</param>
    /// <param name="userId">用户；<see langword="null"/> 时只有租户。</param>
    /// <param name="enforcePermissions">为 <see langword="true"/> 时该客户端的请求使用真实的权限计算（默认放行一切，见 <see cref="TestPermissionBypass"/>）。</param>
    public HttpClient CreateTenantClient(Guid tenantId, Guid? userId, bool enforcePermissions = false)
    {
        var client = CreateClient();
        if (enforcePermissions)
        {
            client.DefaultRequestHeaders.Add(TestPermissionBypass.EnforceHeader, "true");
        }

        client.DefaultRequestHeaders.Add(TestAuthHandler.TenantHeader, tenantId.ToString());
        if (userId is { } user)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, user.ToString());
        }

        return client;
    }

    /// <summary>以运营账号（令牌无租户）调用宿主（BE-402）。</summary>
    /// <param name="role">运营角色：<c>super_admin</c> 或 <c>operator</c>。</param>
    /// <param name="operatorId">运营账号 ID，缺省随机。</param>
    public HttpClient CreateOperatorClient(string role = "operator", Guid? operatorId = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.OpsRoleHeader, role);
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, (operatorId ?? Guid.CreateVersion7()).ToString());
        return client;
    }

    /// <summary>
    /// 以 <c>erp_owner</c> 为宿主中注册的每个租户上下文建表（RLS、<c>ext</c> 列与 GIN 索引由内核生成）。
    /// 迁移执行器就绪后改为执行迁移（ADR 0009 #15）。
    /// </summary>
    public async Task CreateTenantTablesAsync(CancellationToken cancellationToken)
    {
        // 先建好宿主：WebApplicationFactory 惰性构建，ConfigureTestServices 此时才记录租户上下文类型
        var services = Services;
        if (TenantDbContextTypes.Count == 0)
        {
            throw new InvalidOperationException("宿主中没有发现任何 TenantDbContext，测试数据库无法建表。");
        }

        foreach (var contextType in TenantDbContextTypes)
        {
            string script;
            await using (var scope = services.CreateAsyncScope())
            {
                var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
                script = context.Database.GenerateCreateScript();
            }

            await database.ExecuteAsOwnerAsync(script, cancellationToken);
        }

        // 平台层表（登录账号等）：业务模块经 ITenantUserAccountRegistry 同步登录账号（BE-102），宿主里它是真实实现
        string platformScript;
        await using (var scope = services.CreateAsyncScope())
        {
            platformScript = scope.ServiceProvider.GetRequiredService<SystemDbContext>().Database.GenerateCreateScript();
        }

        await database.ExecuteAsOwnerAsync(platformScript, cancellationToken);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:App", database.AppConnectionString);
        builder.UseSetting("ConnectionStrings:Platform", database.PlatformConnectionString);

        // 租户到期扫描（BE-404）不在测试宿主里后台运行：用例直接调用扫描，避免与用例改动的数据互相干扰
        builder.UseSetting("Tenancy:LifecycleSweepInterval", "00:00:00");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<Platform.Kernel.MultiTenancy.ITenantEntitlements>(Entitlements);
            TestPermissionBypass.Install(services);

            services.RemoveAll<Platform.Kernel.Messaging.ISmsSender>();
            services.AddSingleton<Platform.Kernel.Messaging.ISmsSender>(Sms);

            // 附件直传不碰真实对象存储（BE-109）
            services.RemoveAll<Platform.Kernel.Attachments.IObjectStorage>();
            services.AddSingleton(Storage);
            services.AddSingleton<Platform.Kernel.Attachments.IObjectStorage>(Storage);

            TenantDbContextTypes = [.. services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsSubclassOf(typeof(TenantDbContext)))
                .Distinct()];

            // 测试认证方案设为默认方案，替代宿主默认的 OpenIddict 令牌校验
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        });
    }
}
