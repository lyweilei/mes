using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>
/// 导入接口（F-K09），挂在 <c>/api/kernel/imports</c> 下。导入权限随对象而不同，由用例按对象的声明判定（同打印），不写在路由上。
/// 导入本身是后台任务：上传只返回任务 ID，进度、结果与错误回执在任务中心（<c>/api/kernel/jobs</c>）。
/// </summary>
internal static class ImportEndpoints
{
    public static void MapImport(this IEndpointRouteBuilder kernel)
    {
        var imports = kernel.MapGroup("/imports").RequireAuthorization();

        imports.MapGet("/objects", async (ImportService service, CancellationToken cancellationToken) =>
                (await service.ListObjectsAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .ExemptFromTenantIsolation("可导入对象由各模块在代码中声明，所有租户相同，不访问租户数据")
            .WithName("ListImportObjects")
            .WithSummary("当前用户可导入的业务对象")
            .Produces<List<ImportObjectDto>>();

        imports.MapGet("/objects/{objectCode}/template", async (string objectCode, ImportService service, CancellationToken cancellationToken) =>
                (await service.GetTemplateAsync(objectCode, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(file => Results.File(file.Content, ListExcelWriter.ContentType, file.FileName)))
            .Produces(StatusCodes.Status200OK, responseType: null, ListExcelWriter.ContentType)
            .AddOpenApiOperationTransformer(DescribeFileResponse)
            .WithName("DownloadImportTemplate")
            .WithSummary("下载导入模板：预置字段与当前租户可导入的自定义字段，主从对象含明细工作表");

        imports.MapPost("/objects/{objectCode}", async (
                string objectCode,
                [FromForm] IFormFile file,
                [FromForm] string? mode,
                [FromForm] bool? dryRun,
                ImportService service,
                CancellationToken cancellationToken) =>
            {
                await using var stream = file.OpenReadStream();
                return (await service.EnqueueAsync(objectCode, stream, file.Length, file.FileName, mode, dryRun ?? false, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(job => Results.Accepted(null, job));
            })
            .DisableAntiforgery()
            .AddOpenApiOperationTransformer(DescribeUploadBody)
            .WithName("ImportObject")
            .WithSummary("上传 xlsx 并提交导入任务；mode 为 partial（默认，部分导入）或 all（整批导入），dryRun 为真时只校验不落库")
            .Produces<ImportJobDto>(StatusCodes.Status202Accepted);
    }

    /// <summary>
    /// 请求体描述为一个平铺的 multipart 对象（<c>file</c> 为二进制，<c>mode</c>、<c>dryRun</c> 可选）：默认生成的 <c>allOf</c> 嵌套形式
    /// NSwag 不会展开，生成的客户端方法就没有文件参数；平铺后得到 <c>FileParameter</c>（FE-003、FE-303）。
    /// </summary>
    private static Task DescribeUploadBody(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.RequestBody?.Content is { } content && content.TryGetValue("multipart/form-data", out var media))
        {
            media.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string>(StringComparer.Ordinal) { "file" },
                Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                {
                    ["file"] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
                    ["mode"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                    ["dryRun"] = new OpenApiSchema { Type = JsonSchemaType.Boolean | JsonSchemaType.Null },
                },
            };
        }

        return Task.CompletedTask;
    }

    /// <summary>200 响应描述为内联的二进制内容，NSwag 据此生成返回 <c>FileResponse</c> 的客户端方法（同导出，ADR 0016 #10）。</summary>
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
