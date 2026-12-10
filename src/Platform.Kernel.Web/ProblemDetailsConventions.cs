using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Platform.Kernel.Web;

/// <summary>
/// 所有错误响应的唯一出口（docs/standards/04 §2）。业务失败、未处理异常、框架生成的状态码（404、405、绑定失败……）
/// 都经过 <see cref="Customize"/>：补齐 <c>code</c> / <c>messageKey</c>、渲染 <c>title</c>、写入 <c>traceId</c>，
/// 生产环境不暴露异常细节。
/// </summary>
public static class ProblemDetailsConventions
{
    public const string CodeKey = "code";
    public const string MessageKeyKey = "messageKey";
    public const string ArgsKey = "args";
    public const string TraceIdKey = "traceId";
    public const string ErrorsKey = "errors";

    /// <summary>RFC 9457 默认类型：错误的语义由 <c>code</c> 表达，不另设类型 URI。</summary>
    public const string DefaultType = "about:blank";

    public static void Customize(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.HttpContext;
        var problem = context.ProblemDetails;
        var status = problem.Status ?? httpContext.Response.StatusCode;
        problem.Status = status;

        if (problem.Extensions.TryGetValue(CodeKey, out var existing) && existing is string code)
        {
            problem.Extensions[MessageKeyKey] ??= "error." + code;
        }
        else
        {
            var mapped = ErrorStatusCodes.ForStatusCode(status);
            code = mapped.Code;
            problem.Extensions[CodeKey] = code;
            problem.Extensions[MessageKeyKey] = mapped.MessageKey;
        }

        var traceId = TraceIds.Current(httpContext);
        var args = problem.Extensions.TryGetValue(ArgsKey, out var rawArgs) && rawArgs is IReadOnlyDictionary<string, object?> existingArgs
            ? new Dictionary<string, object?>(existingArgs, StringComparer.Ordinal)
            : new Dictionary<string, object?>(StringComparer.Ordinal);
        if (code == CommonErrors.ServerError.Code)
        {
            args["traceId"] = traceId;
        }

        if (args.Count > 0)
        {
            problem.Extensions[ArgsKey] = args;
        }
        else
        {
            problem.Extensions.Remove(ArgsKey);
        }

        var catalog = httpContext.RequestServices.GetRequiredService<ErrorMessageCatalog>();
        problem.Title = catalog.Render((string)problem.Extensions[MessageKeyKey]!, args);
        problem.Type = DefaultType;
        problem.Extensions[TraceIdKey] = traceId;
        problem.Extensions.Remove("requestId");

        var exception = context.Exception ?? httpContext.Features.Get<IExceptionHandlerFeature>()?.Error;
        if (exception is not null)
        {
            // 面向开发的细节只在开发环境返回；生产环境不暴露异常消息与堆栈（04 §2）
            var environment = httpContext.RequestServices.GetRequiredService<IHostEnvironment>();
            problem.Detail = environment.IsDevelopment() ? exception.ToString() : null;
        }
    }

    /// <summary>把业务失败转成 ProblemDetails（不含由 <see cref="Customize"/> 统一补齐的部分）。</summary>
    internal static Microsoft.AspNetCore.Mvc.ProblemDetails FromError(AppError error)
    {
        var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = ErrorStatusCodes.ToStatusCode(error.Code.Kind),
            Detail = error.Detail,
        };
        problem.Extensions[CodeKey] = error.Code.Code;
        problem.Extensions[MessageKeyKey] = error.Code.MessageKey;
        if (error.Args.Count > 0)
        {
            problem.Extensions[ArgsKey] = error.Args;
        }

        if (error.FieldErrors.Count > 0)
        {
            problem.Extensions[ErrorsKey] = error.FieldErrors;
        }

        return problem;
    }
}
