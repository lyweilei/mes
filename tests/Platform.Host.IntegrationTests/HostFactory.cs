using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Platform.Host.IntegrationTests;

/// <summary>
/// 宿主测试用的工厂：任务中心改为进程内直接执行。默认的 Hangfire 模式会启动真实的后台服务器去连数据库，
/// 本项目的测试不起数据库，连不上时服务器关闭会等到超时（约 1 分钟），让测试类清理阶段失败。
/// </summary>
public sealed class HostFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting("Jobs:Mode", "Inline");
    }
}
