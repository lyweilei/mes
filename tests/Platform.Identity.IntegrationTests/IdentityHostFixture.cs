using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Kernel.Accounts;
using Platform.Kernel.AuditLog.Persistence;
using Platform.Kernel.Data;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Platform.Identity.IntegrationTests.IdentityHostFixture))]

// 用例共用一个可拨动的时钟：串行执行，避免一个用例拨快时钟让另一个用例的验证码过期
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace Platform.Identity.IntegrationTests;

/// <summary>
/// 真实宿主（<c>Program</c>，含 OpenIddict）+ 按 <c>deploy/postgres/init</c> 初始化的 PostgreSQL。平台层表由 <see cref="SystemDbContext"/> 的建表脚本创建。
/// 短信发送器换成记录验证码的假实现，时钟换成可拨动的 <see cref="FakeTimeProvider"/>。
/// </summary>
public sealed class IdentityHostFixture : IAsyncLifetime
{
    /// <summary>测试专用：回显当前请求的租户上下文，验证令牌经 TenantContextMiddleware 建立了租户。</summary>
    public const string WhoAmIPath = "/__test/whoami";

    /// <summary>测试专用：回显 OpenIddict 校验端为当前令牌建立的认证到期时间（SignalR 据此在令牌到期时关闭连接）。</summary>
    public const string AuthExpiryPath = "/__test/auth-expiry";

    /// <summary>设备维度日上限，调小以便测试。</summary>
    public const int DeviceDailyLimit = 3;

    private IdentityWebApplicationFactory? _factory;

    public MesPostgresDatabase Database { get; } = new();

    public FakeTimeProvider Time { get; } = new(TimeProvider.System.GetUtcNow());

    public CapturingSmsSender Sms { get; } = new();

    internal FakeWechatClient Wechat { get; } = new();

    public IServiceProvider Services => Factory.Services;

    private IdentityWebApplicationFactory Factory => _factory ?? throw new InvalidOperationException("夹具尚未初始化。");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);
        _factory = new IdentityWebApplicationFactory(this);

        string script;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            script = scope.ServiceProvider.GetRequiredService<SystemDbContext>().Database.GenerateCreateScript();
        }

        await Database.ExecuteAsOwnerAsync(script, cancellationToken);

        // 登录会写操作日志（F-K10），需要日志表
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            script = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>().Database.GenerateCreateScript();
        }

        await Database.ExecuteAsOwnerAsync(script, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    public HttpClient CreateClient(string? accessToken = null)
    {
        var client = Factory.CreateClient();
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }

    /// <summary>用额外的服务替换创建客户端（同一数据库与配置），用于演练并发时序。</summary>
    public HttpClient CreateClient(Action<IServiceCollection> configureServices) =>
        Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(configureServices)).CreateClient();

    /// <summary>登记一个启用的账号，返回其租户与用户。</summary>
    public async Task<TenantUserIdentity> RegisterAccountAsync(string phone)
    {
        var identity = new TenantUserIdentity(Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ITenantUserAccountRegistry>()
            .RegisterAsync(identity.TenantId, identity.UserId, phone, TestContext.Current.CancellationToken);
        result.IsSuccess.ShouldBeTrue();
        return identity;
    }

    /// <summary>登记一个启用的运营账号（经与运营后台相同的存储），返回其 ID。</summary>
    public async Task<Guid> RegisterOperatorAsync(string phone, string role = OperatorRoles.Operator)
    {
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<OperatorAccountStore>()
            .CreateAsync(Guid.CreateVersion7(), new CreateOperatorAccountRequest(phone, "测试账号", role), TestContext.Current.CancellationToken);
        result.IsSuccess.ShouldBeTrue();
        return result.Value.Id;
    }

    public async Task SetEnabledAsync(Guid userId, bool enabled)
    {
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ITenantUserAccountRegistry>()
            .SetEnabledAsync(userId, enabled, TestContext.Current.CancellationToken);
        result.IsSuccess.ShouldBeTrue();
    }

    private sealed class IdentityWebApplicationFactory(IdentityHostFixture fixture) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:App", fixture.Database.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Platform", fixture.Database.PlatformConnectionString);
            builder.UseSetting("Tenancy:LifecycleSweepInterval", "00:00:00");
            builder.UseSetting("Identity:Sms:DeviceDailyLimit", DeviceDailyLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));

            builder.UseSetting("Identity:WeChat:AppId", "wx-test-app");
            builder.UseSetting("Identity:WeChat:AppSecret", "test-secret");
            builder.UseSetting("Identity:WeChat:RedirectUri", "https://example.test/login/wechat");
            builder.UseSetting("Identity:WeChat:OperatorRedirectUri", "https://example.test/ops/login/wechat");

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<Platform.Identity.Wechat.IWechatOAuthClient>();
                services.AddSingleton<Platform.Identity.Wechat.IWechatOAuthClient>(fixture.Wechat);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(fixture.Time);
                services.RemoveAll<ISmsSender>();
                services.AddSingleton<ISmsSender>(fixture.Sms);
                services.AddTransient<IStartupFilter, WhoAmIStartupFilter>();
                Platform.Testing.TestPermissionBypass.Install(services); // 本夹具不建租户表，权限计算放行
            });
        }
    }

    /// <summary>挂在管道末尾（宿主的认证与租户上下文中间件之后），只处理 <see cref="WhoAmIPath"/>。</summary>
    private sealed class WhoAmIStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Path == AuthExpiryPath)
                {
                    var result = await context.AuthenticateAsync(OpenIddict.Validation.AspNetCore.OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
                    await context.Response.WriteAsJsonAsync(new AuthExpiry(result.Succeeded, result.Properties?.ExpiresUtc));
                    return;
                }

                if (context.Request.Path != WhoAmIPath)
                {
                    await nextMiddleware(context);
                    return;
                }

                var tenant = context.RequestServices.GetRequiredService<ITenantContext>();
                await context.Response.WriteAsJsonAsync(new WhoAmI(tenant.TenantId, tenant.UserId));
            });
        };
    }
}

/// <summary>认证到期时间回显。</summary>
public sealed record AuthExpiry(bool Succeeded, DateTimeOffset? ExpiresUtc);

/// <summary>租户上下文回显。</summary>
public sealed record WhoAmI(Guid? TenantId, Guid? UserId);

/// <summary>假的微信开放平台：按授权码返回预置的 openid，未预置的授权码视为被微信拒绝。</summary>
internal sealed class FakeWechatClient : Platform.Identity.Wechat.IWechatOAuthClient
{
    private readonly ConcurrentDictionary<string, string> _openIds = new(StringComparer.Ordinal);

    public void Map(string code, string openId) => _openIds[code] = openId;

    public Task<Platform.Identity.Wechat.WechatIdentity?> ExchangeCodeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(_openIds.TryGetValue(code, out var openId) ? new Platform.Identity.Wechat.WechatIdentity(openId, null) : null);
}

/// <summary>记录发出的验证码；可切换为发送失败。</summary>
public sealed class CapturingSmsSender : ISmsSender
{
    private readonly ConcurrentDictionary<string, List<string>> _codes = new(StringComparer.Ordinal);

    public bool Fail { get; set; }

    public Task SendVerificationCodeAsync(string phone, string code, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new HttpRequestException("短信服务商不可用（测试）");
        }

        _codes.AddOrUpdate(phone, _ => [code], (_, list) => [.. list, code]);
        return Task.CompletedTask;
    }

    public IReadOnlyList<string> CodesSentTo(string phone) => _codes.TryGetValue(phone, out var codes) ? codes : [];

    public string LastCodeSentTo(string phone) => CodesSentTo(phone)[^1];
}
