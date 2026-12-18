using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Jobs;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.TenantExport;

/// <summary>租户数据导出的装配与接口（BE-407，PRD F-O06，ADR 0090）。</summary>
public static class TenantExportExtensions
{
    /// <summary>设备标识请求头（与登录同名，验证码的设备维度限流用）。</summary>
    private const string DeviceIdHeader = "X-Device-Id";

    private const int MaxDeviceIdLength = 128;

    /// <summary>
    /// 注册全量导出：申请用例与后台任务处理器。宿主在 <c>AddKernelMetadata</c>、<c>AddKernelAttachments</c>、<c>AddAppModules</c>、
    /// <c>AddKernelJobs</c> 与身份服务之后调用一次。
    /// </summary>
    public static IServiceCollection AddKernelTenantExport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<TenantExportService>();
        services.AddJobHandler<TenantExportJobHandler>();
        return services;
    }

    /// <summary>映射接口：<c>/api/kernel/tenant-export/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelTenantExport(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/kernel/tenant-export").WithTags("kernel").RequireAuthorization();

        group.MapPost("/verification-codes", async (HttpContext httpContext, TenantExportService service, CancellationToken cancellationToken) =>
                (await service.SendCodeAsync(httpContext.Connection.RemoteIpAddress?.ToString(), ReadDeviceId(httpContext), cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.TenantExportManage)
            .ExemptFromTenantIsolation("验证码只发给申请人自己的手机号，不读写任何租户业务数据；账号按令牌里的租户与用户查找")
            .WithName("SendTenantExportCode")
            .WithSummary("向申请人自己的手机号发送全量导出的二次验证码")
            .Produces<TenantExportCodeDto>();

        group.MapPost("/", async (TenantExportRequest request, TenantExportService service, CancellationToken cancellationToken) =>
                (await service.RequestAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult(job => Results.Accepted(null, job)))
            .RequirePermission(KernelPermissions.TenantExportManage)
            .ExemptFromTenantIsolation("只提交当前租户的导出任务，任务与结果文件归属见任务中心隔离用例；导出内容由租户上下文与 RLS 限定")
            .WithName("RequestTenantExport")
            .WithSummary("验证码通过后提交全量数据导出任务（全部业务数据 CSV + 附件，打包为 zip），结果在任务中心下载")
            .Produces<TenantExportJobDto>(StatusCodes.Status202Accepted);

        return endpoints;
    }

    private static string? ReadDeviceId(HttpContext httpContext)
    {
        var value = httpContext.Request.Headers[DeviceIdHeader].ToString().Trim();
        return value.Length == 0 ? null : value.Length > MaxDeviceIdLength ? value[..MaxDeviceIdLength] : value;
    }
}
