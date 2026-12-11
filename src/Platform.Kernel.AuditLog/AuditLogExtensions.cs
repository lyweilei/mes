using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Auditing;
using Platform.Kernel.AuditLog.Persistence;
using Platform.Kernel.Data;

namespace Platform.Kernel.AuditLog;

/// <summary>操作日志的装配（BE-108）。</summary>
public static class AuditLogExtensions
{
    /// <summary>注册日志上下文（<c>kernel</c> schema）与 <see cref="IAuditLog"/>；宿主在 <c>AddKernelData</c> 之后调用一次。</summary>
    public static IServiceCollection AddKernelAuditLog(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<AuditLogDbContext>(AuditLogDbContext.SchemaName);
        services.AddScoped<AuditLogService>();
        services.AddScoped<IAuditLog>(provider => provider.GetRequiredService<AuditLogService>());
        return services;
    }

    /// <summary>映射日志查询接口：<c>/api/kernel/audit-logs/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelAuditLog(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapAuditLogs();
        return endpoints;
    }
}
