using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Web;

/// <summary>按租户开通的模块拦截接口（BE-403，PRD F-O02）。</summary>
public static class ModuleAccessExtensions
{
    /// <summary>
    /// 要求当前租户已开通 <paramref name="moduleCode"/>，否则返回 403 <c>tenant.module.not_enabled</c>。
    /// 每个请求重新读取租户记录，运营加购模块后下一个请求即生效；没有租户上下文（匿名端点）时不拦截，登录与授权由其他环节负责。
    /// </summary>
    public static TBuilder RequireModuleEnabled<TBuilder>(this TBuilder builder, string moduleCode)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleCode);

        builder.AddEndpointFilter(async (context, next) =>
        {
            var services = context.HttpContext.RequestServices;
            if (services.GetRequiredService<ITenantContext>().TenantId is { } tenantId
                && !await services.GetRequiredService<ITenantModules>().IsEnabledAsync(tenantId, moduleCode, context.HttpContext.RequestAborted).ConfigureAwait(false))
            {
                return new AppError(TenantAccessErrors.ModuleNotEnabled).ToHttpResult();
            }

            return await next(context).ConfigureAwait(false);
        });
        return builder;
    }
}
