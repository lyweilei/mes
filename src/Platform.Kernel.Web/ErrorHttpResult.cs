using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Kernel.Web;

/// <summary>把 <see cref="AppError"/> 写成 ProblemDetails 响应；经由 <see cref="IProblemDetailsService"/>，与其他错误走同一套约定。</summary>
public sealed class ErrorHttpResult(AppError error) : IResult, IStatusCodeHttpResult
{
    public AppError Error { get; } = error ?? throw new ArgumentNullException(nameof(error));

    public int StatusCode => ErrorStatusCodes.ToStatusCode(Error.Code.Kind);

    int? IStatusCodeHttpResult.StatusCode => StatusCode;

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.StatusCode = StatusCode;
        var problemDetailsService = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problemDetailsService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = ProblemDetailsConventions.FromError(Error),
        });
    }
}

/// <summary>用例结果到 HTTP 响应的转换：成功走 <c>onSuccess</c>，失败统一为 ProblemDetails。</summary>
public static class ResultHttpExtensions
{
    public static IResult ToHttpResult(this AppError error) => new ErrorHttpResult(error);

    /// <summary>无返回值的结果：成功为 204。</summary>
    public static IResult ToHttpResult(this Result result) =>
        result.IsSuccess ? Results.NoContent() : new ErrorHttpResult(result.Error);

    public static IResult ToHttpResult(this Result result, Func<IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess() : new ErrorHttpResult(result.Error);
    }

    /// <summary>有返回值的结果：成功默认 200 + 值。</summary>
    public static IResult ToHttpResult<T>(this Result<T> result) =>
        result.IsSuccess ? Results.Ok(result.Value) : new ErrorHttpResult(result.Error);

    public static IResult ToHttpResult<T>(this Result<T> result, Func<T, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsSuccess ? onSuccess(result.Value) : new ErrorHttpResult(result.Error);
    }
}
