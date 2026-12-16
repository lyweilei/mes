using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Platform.Kernel.Data;

namespace Mes.DevBootstrap;

/// <summary>
/// 按开发环境（<c>appsettings.Development.json</c> + 环境变量）构建宿主，但不监听端口、不处理请求：
/// 只用它的服务容器解析各 DbContext 与账号登记服务，保证建表脚本与宿主运行时的模型完全一致。
/// </summary>
internal sealed class DevHostFactory : WebApplicationFactory<Program>
{
    /// <summary>环境名固定为 Development：本工具不得指向其他环境的数据库。</summary>
    public const string EnvironmentName = "Development";

    /// <summary>宿主中注册的全部租户上下文（宿主构建后才有值）。</summary>
    public IReadOnlyList<Type> TenantDbContextTypes { get; private set; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);

        // 宿主的请求日志、EF 日志对本工具无用，只保留警告以上
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        // 本工具只建表、登记账号：不启动后台作业执行器，也不碰 Hangfire 存储
        builder.UseSetting("Jobs:Mode", "Inline");

        builder.ConfigureTestServices(services =>
        {
            TenantDbContextTypes = [.. services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsSubclassOf(typeof(TenantDbContext)))
                .Distinct()
                .OrderBy(type => type.FullName, StringComparer.Ordinal)];
        });
    }
}
