using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks.Concurrency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Web;

/// <summary>内核 Web 约定的装配。</summary>
public static class KernelWebExtensions
{
    /// <summary>OpenAPI 文档路径（只在内网可达：网关只转发 /api 与 /ops-api）。</summary>
    public const string OpenApiRoute = "/openapi/{documentName}.json";

    /// <summary>统一错误响应（ProblemDetails + 错误码 + 文案键 + traceId）。宿主与网关都调用。</summary>
    public static IServiceCollection AddKernelProblemDetails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(_ => ErrorMessageCatalog.LoadEmbedded());
        services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsConventions.Customize);
        return services;
    }

    /// <summary>宿主的全部 Web 约定：统一错误响应、JSON 约定（枚举为蛇形字符串、数字严格为 JSON 数字，docs/standards/01 §6）、OpenAPI。</summary>
    public static IServiceCollection AddKernelWeb(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddKernelProblemDetails();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
            // 数字只接受 JSON 数字（Web 默认还接受数字字符串）：OpenAPI 文档因此把整数描述为 integer 而不是 integer | string，
            // 生成的前端客户端（FE-003）类型才准确。需要精确小数的数量、金额本来就以字符串传输（docs/standards/01 §6）
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        services.AddOpenApi(OpenApiConventions.DocumentName, OpenApiConventions.Configure);
        return services;
    }

    /// <summary>
    /// 响应追踪号、未处理异常 → 500、无响应体的错误状态码 → ProblemDetails。放在管道最前（请求日志之后）。
    /// </summary>
    public static IApplicationBuilder UseKernelWeb(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseMiddleware<TraceIdMiddleware>();
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            // 请求体格式错误等由框架抛出的 BadHttpRequestException 是客户端错误，不是 500；
            // 用例没有转换的乐观并发冲突兜底为 409 common.concurrency.conflict（ADR 0018）
            StatusCodeSelector = exception => exception switch
            {
                BadHttpRequestException badRequest => badRequest.StatusCode,
                ConcurrencyConflictException => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status500InternalServerError,
            },
            SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException or ConcurrencyConflictException,
        });
        app.UseStatusCodePages();
        return app;
    }

    /// <summary>映射 OpenAPI 文档端点。</summary>
    public static IEndpointConventionBuilder MapKernelOpenApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints.MapOpenApi(OpenApiRoute).ExemptFromTenantIsolation("OpenAPI 文档描述接口结构，不访问租户数据");
    }
}
