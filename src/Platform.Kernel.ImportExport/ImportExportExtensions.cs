using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;
using Platform.Kernel.Auditing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport;

/// <summary>导入导出内核的装配与接口约定（ADR 0016）。</summary>
public static class ImportExportExtensions
{
    /// <summary>
    /// 注册列表导出。依赖 <see cref="Lists.IListSchemaProvider"/> 与 <see cref="Lists.IListRowSource"/>（动态列表 BE-010 提供），
    /// 宿主在注册它们的同时调用本方法。
    /// </summary>
    public static IServiceCollection AddKernelListExport(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ImportExportOptions>()
            .Bind(configuration.GetSection(ImportExportOptions.SectionName))
            .Validate(options => TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out _), "ImportExport:TimeZone 不是有效的时区")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => LocaleResources.LoadEmbedded());
        services.TryAddScoped<ListExportService>();
        return services;
    }

    /// <summary>
    /// 映射导出接口（契约 §7.5）：<c>POST {pattern}</c>，请求 <see cref="ExportRequest"/>，成功返回 xlsx 文件
    /// （200，<c>Content-Disposition: attachment</c>，文件名 UTF-8 编码）。模块在自己的路由组里一行接入：
    /// <code>
    /// endpoints.MapListExport("/materials/export", "basedata.material").WithName("ExportMaterials").WithSummary("导出物料");
    /// </code>
    /// 与其他接口一样，调用方还要补 <c>.WithName</c>，并在跨租户回归测试中登记用例。
    /// </summary>
    public static RouteHandlerBuilder MapListExport(this IEndpointRouteBuilder endpoints, string pattern, string objectCode)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);

        return endpoints.MapPost(pattern, async (ExportRequest request, ListExportService service, IServiceProvider services, CancellationToken cancellationToken) =>
            {
                var exported = await service.ExportAsync(objectCode, request, cancellationToken).ConfigureAwait(false);
                if (exported.IsSuccess && services.GetService<IAuditLog>() is { } audit)
                {
                    // 导出记入操作日志（F-K10）：谁、导出了哪个对象的多少行
                    await audit.WriteAsync(
                        new AuditEntry
                        {
                            Category = AuditCategories.ImportExport,
                            Action = AuditActions.Export,
                            ObjectCode = objectCode,
                            Detail = $"rows={exported.Value.RowCount}; file={exported.Value.FileName}",
                        },
                        cancellationToken).ConfigureAwait(false);
                }

                return exported.ToHttpResult(file => Results.File(file.Content, ListExcelWriter.ContentType, file.FileName));
            })
            .Produces(StatusCodes.Status200OK, responseType: null, ListExcelWriter.ContentType)
            .WithoutIdempotency("导出只读，重复请求应按当前数据重新生成；文件也不应保存为幂等响应（ADR 0018）")
            .AddOpenApiOperationTransformer(DescribeFileResponse);
    }

    /// <summary>
    /// 200 响应描述为内联的二进制内容（<c>type: string, format: binary</c>）：NSwag 据此为生成的客户端方法返回 <c>FileResponse</c>（FE-003），
    /// 页面拿到 Blob 后下载（ADR 0012 #8）。
    /// </summary>
    private static Task DescribeFileResponse(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.Responses?.TryGetValue("200", out var response) == true && response.Content is { } content)
        {
            content[ListExcelWriter.ContentType] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
            };
        }

        return Task.CompletedTask;
    }
}
