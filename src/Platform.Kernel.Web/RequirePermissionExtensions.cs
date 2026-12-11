using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Errors;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Web;

/// <summary>端点要求的功能权限项，写在端点元数据里，供架构测试核对「引用的权限项都已声明」。</summary>
public sealed record RequiredPermissionMetadata(string Code);

/// <summary>端点的功能权限校验（F-K07，按钮级）。前端只负责隐藏入口，真正的拦截在这里。</summary>
public static class RequirePermissionExtensions
{
    /// <summary>
    /// 要求当前用户拥有 <paramref name="code"/>，否则返回 403 <c>perm.function.denied</c>。
    /// 权限在每个请求里重新读取，角色变更下一个请求即生效。
    /// </summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string code)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        var metadata = new RequiredPermissionMetadata(code);
        builder.Add(endpoint => endpoint.Metadata.Add(metadata));
        builder.AddEndpointFilter(async (context, next) =>
        {
            var permissions = await context.HttpContext.RequestServices.GetRequiredService<IPermissionService>()
                .GetAsync(context.HttpContext.RequestAborted).ConfigureAwait(false);
            return permissions.Has(code)
                ? await next(context).ConfigureAwait(false)
                : new AppError(PermErrors.FunctionDenied).ToHttpResult();
        });
        return builder;
    }
}
