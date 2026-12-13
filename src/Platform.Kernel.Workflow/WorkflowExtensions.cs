using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Modularity;

namespace Platform.Kernel.Workflow;

/// <summary>单据状态机的装配（BE-201）。</summary>
public static class WorkflowExtensions
{
    /// <summary>注册 <see cref="IStateMachineService"/>；宿主在 <c>AddAppModules</c> 与 <c>AddKernelPermissions</c> 之后调用一次。</summary>
    public static IServiceCollection AddKernelWorkflow(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(provider => new StateMachineCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddScoped<IStateMachineService, StateMachineService>();
        return services;
    }
}
