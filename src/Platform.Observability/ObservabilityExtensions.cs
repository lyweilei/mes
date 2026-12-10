using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Platform.Observability;

/// <summary>
/// 日志、追踪、指标的统一装配（方案 §8「可观测」）。
/// <list type="bullet">
/// <item>日志：Serilog 结构化日志写控制台（开发环境可读文本，其他环境紧凑 JSON），每条日志带 <c>TraceId</c> / <c>SpanId</c>，手机号兜底脱敏</item>
/// <item>追踪：ASP.NET Core、HttpClient（含网关转发）、Npgsql；配置了 <c>Otlp:Endpoint</c> 时以 OTLP 导出（本地为 Jaeger）</item>
/// <item>指标：ASP.NET Core、HttpClient、运行时、Npgsql；<c>Otlp:ExportMetrics</c> 为 true 时以 OTLP 导出</item>
/// </list>
/// </summary>
public static class ObservabilityExtensions
{
    /// <summary>OTLP 端点配置键；为空时不导出（例如单元测试、无采集器的环境）。</summary>
    public const string OtlpEndpointKey = "Otlp:Endpoint";

    /// <summary>是否以 OTLP 导出指标。Jaeger 不接收指标，本地默认关闭；接入 Prometheus / 采集器的环境打开。</summary>
    public const string OtlpExportMetricsKey = "Otlp:ExportMetrics";

    /// <summary>Npgsql 的 ActivitySource 与 Meter 名称（等价于 Npgsql.OpenTelemetry 的 AddNpgsql，不必引入该包）。</summary>
    private const string NpgsqlInstrumentationName = "Npgsql";

    private const string DevelopmentTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj} {TraceId}{NewLine}{Exception}";

    /// <param name="builder">应用构建器。</param>
    /// <param name="serviceName">服务名，如 <c>mes-host</c>、<c>mes-gateway</c>，用于日志与追踪的资源标识。</param>
    public static WebApplicationBuilder AddPlatformObservability(this WebApplicationBuilder builder, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var configuration = builder.Configuration;
        var isDevelopment = builder.Environment.IsDevelopment();
        var serviceVersion = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

        builder.Services.AddSerilog((services, logger) =>
        {
            logger
                .ReadFrom.Configuration(configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Service", serviceName)
                .Enrich.With(new PhoneMaskingEnricher()); // 放在最后：前面所有来源的属性都经过脱敏

            if (isDevelopment)
            {
                logger.WriteTo.Console(outputTemplate: DevelopmentTemplate, formatProvider: System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            }
        });

        var otlpEndpoint = configuration[OtlpEndpointKey];
        var exportMetrics = configuration.GetValue<bool>(OtlpExportMetricsKey);

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: serviceVersion))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation(options => options.Filter = context => !IsHealthCheck(context))
                    .AddHttpClientInstrumentation()
                    .AddSource(NpgsqlInstrumentationName);

                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    tracing.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint));
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(NpgsqlInstrumentationName);

                if (!string.IsNullOrWhiteSpace(otlpEndpoint) && exportMetrics)
                {
                    metrics.AddOtlpExporter(options => options.Endpoint = new Uri(otlpEndpoint));
                }
            });

        return builder;
    }

    /// <summary>每个请求一条摘要日志（方法、路径、状态码、耗时）。放在管道最前。健康检查降为 Verbose，避免刷屏。</summary>
    public static IApplicationBuilder UsePlatformRequestLogging(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseSerilogRequestLogging(options => options.GetLevel = (context, _, exception) =>
            exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError ? LogEventLevel.Error
            : IsHealthCheck(context) ? LogEventLevel.Verbose
            : LogEventLevel.Information);
    }

    private static bool IsHealthCheck(HttpContext context) => context.Request.Path.StartsWithSegments("/health");
}
