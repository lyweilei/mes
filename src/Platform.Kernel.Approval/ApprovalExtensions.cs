using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Approval.Persistence;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Modularity;

namespace Platform.Kernel.Approval;

/// <summary>审批流的装配（BE-206）。</summary>
public static class ApprovalExtensions
{
    /// <summary>
    /// 注册审批上下文（<c>kernel</c> schema）与 <see cref="IApprovalService"/>；宿主在 <c>AddKernelData</c>、<c>AddAppModules</c>、
    /// <c>AddKernelPermissions</c> 之后调用一次。声明了审批对象的模块须同时注册同代码的 <see cref="IApprovalCallback"/>。
    /// </summary>
    public static IServiceCollection AddKernelApproval(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddTenantDbContext<ApprovalDbContext>(ApprovalDbContext.SchemaName);
        services.TryAddSingleton(provider => new ApprovalCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddScoped<IApprovalNotifier, ApprovalNotifier>();
        services.TryAddScoped<ApproverResolver>();
        services.TryAddScoped<ApprovalFlowService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, ApprovalConfigSection>());
        services.TryAddScoped<ApprovalService>();
        services.TryAddScoped<IApprovalService>(provider => provider.GetRequiredService<ApprovalService>());
        return services;
    }

    /// <summary>映射审批接口：<c>/api/kernel/approval/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelApproval(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapApproval();
        return endpoints;
    }
}
