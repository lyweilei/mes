using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Validation.AspNetCore;
using Platform.Kernel.Web;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Platform.Gateway;

/// <summary>
/// 紧跟 <c>UseAuthentication</c>：网关取不到宿主的签名公钥（宿主不可达、元数据异常）时，OpenIddict 以 <c>server_error</c> 拒绝令牌，
/// 默认会变成 500。这里把它转成 503 <c>common.dependency.unavailable</c>，与宿主不可达时转发失败的 502 同属「依赖不可用」。
/// 认证结果由认证处理器按请求缓存，这里读取不会再校验一遍。
/// </summary>
internal sealed partial class IssuerUnavailableMiddleware(RequestDelegate next, ILogger<IssuerUnavailableMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync().ConfigureAwait(false);
        if (result.Failure is not null
            && result.Properties?.Items.TryGetValue(OpenIddictValidationAspNetCoreConstants.Properties.Error, out var error) == true
            && string.Equals(error, Errors.ServerError, StringComparison.Ordinal))
        {
            LogIssuerUnavailable(logger, result.Failure);
            await new ErrorHttpResult(CommonErrors.DependencyUnavailable).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "网关无法校验访问令牌：取不到令牌签发方的元数据或签名公钥")]
    private static partial void LogIssuerUnavailable(ILogger logger, Exception exception);
}
