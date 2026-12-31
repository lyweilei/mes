using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;
using Platform.Kernel.Idempotency;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印接口（F-K08），挂在 <c>/api/kernel/print</c> 下。模板设计需要 <c>kernel.print_template.manage</c>；
/// 按对象选模板、渲染、后台打印只要求登录，对象声明的打印权限由用例判定（权限随对象而不同，不能写在路由上）。
/// </summary>
internal static class PrintEndpoints
{
    public const string PdfContentType = "application/pdf";

    public static void MapPrint(this IEndpointRouteBuilder kernel)
    {
        var print = kernel.MapGroup("/print").RequireAuthorization();

        print.MapGet("/objects", (PrintTemplateService service) => Results.Ok(service.ListObjects()))
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .ExemptFromTenantIsolation("可打印对象由各模块在代码中声明，所有租户相同，不访问租户数据")
            .WithName("ListPrintObjects")
            .WithSummary("可打印的业务对象")
            .Produces<List<PrintObjectDto>>();

        print.MapGet("/objects/{objectCode}/fields", async (string objectCode, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.GetFieldsAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("GetPrintFields")
            .WithSummary("设计器可选的字段：表头字段与各明细表的列")
            .Produces<PrintFieldsDto>();

        print.MapGet("/objects/{objectCode}/templates", async (string objectCode, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListPrintTemplates")
            .WithSummary("某对象的打印模板，按创建顺序（需要该对象的打印权限）")
            .Produces<List<PrintTemplateSummaryDto>>();

        print.MapPost("/objects/{objectCode}/templates", async (string objectCode, SavePrintTemplateRequest request, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.CreateAsync(objectCode, request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"/api/kernel/print/templates/{created.Id}", created)))
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("CreatePrintTemplate")
            .WithSummary("新增打印模板")
            .Produces<PrintTemplateDto>(StatusCodes.Status201Created);

        print.MapPost("/objects/{objectCode}/templates/import", async (string objectCode, PrintTemplateFileDto file, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.ImportAsync(objectCode, file, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"/api/kernel/print/templates/{created.Id}", created)))
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("ImportPrintTemplate")
            .WithSummary("导入模板设计（JSON）：元素 ID 重新分配、附件引用忽略、重名自动加序号")
            .Produces<PrintTemplateDto>(StatusCodes.Status201Created);

        print.MapPost("/templates/{id:guid}/copy", async (Guid id, CopyPrintTemplateRequest request, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.CopyAsync(id, request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"/api/kernel/print/templates/{created.Id}", created)))
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("CopyPrintTemplate")
            .WithSummary("复制模板：副本是可编辑的普通模板（系统模板只能复制）")
            .Produces<PrintTemplateDto>(StatusCodes.Status201Created);

        print.MapPost("/templates/{id:guid}/default", async (Guid id, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.SetDefaultAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("SetDefaultPrintTemplate")
            .WithSummary("设为默认模板：同对象原默认模板随之取消")
            .Produces<PrintTemplateDto>();

        print.MapGet("/templates/{id:guid}/export", async (Guid id, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.ExportAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("ExportPrintTemplate")
            .WithSummary("导出模板设计（JSON，不含附件引用）")
            .Produces<PrintTemplateFileDto>();

        print.MapGet("/templates/{id:guid}", async (Guid id, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("GetPrintTemplate")
            .WithSummary("打印模板（含版面）")
            .Produces<PrintTemplateDto>();

        print.MapPut("/templates/{id:guid}", async (Guid id, SavePrintTemplateRequest request, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("UpdatePrintTemplate")
            .WithSummary("修改打印模板")
            .Produces<PrintTemplateDto>();

        print.MapDelete("/templates/{id:guid}", async (Guid id, PrintTemplateService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .WithName("DeletePrintTemplate")
            .WithSummary("删除打印模板")
            .Produces(StatusCodes.Status204NoContent);

        print.MapPost("/objects/{objectCode}/preview", async (string objectCode, PreviewPrintRequest request, PrintService service, CancellationToken cancellationToken) =>
                (await service.PreviewAsync(objectCode, request, cancellationToken).ConfigureAwait(false)).ToHttpResult(ToPdf))
            .RequirePermission(KernelPermissions.PrintTemplateManage)
            .Produces(StatusCodes.Status200OK, responseType: null, PdfContentType)
            .WithoutIdempotency("预览只读，重复请求应按当前版面重新生成；PDF 也不应保存为幂等响应（ADR 0018）")
            .AddOpenApiOperationTransformer(DescribeFileResponse)
            .WithName("PreviewPrintLayout")
            .WithSummary("预览版面：不保存模板；给记录 ID 用真实数据，否则用示例数据");

        print.MapPost("/render", async (RenderPrintRequest request, PrintService service, CancellationToken cancellationToken) =>
                (await service.RenderAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult(ToPdf))
            .Produces(StatusCodes.Status200OK, responseType: null, PdfContentType)
            .WithoutIdempotency("打印只读，重复请求应按当前数据重新生成；PDF 也不应保存为幂等响应（ADR 0018）")
            .AddOpenApiOperationTransformer(DescribeFileResponse)
            .WithName("RenderPrint")
            .WithSummary("按模板把一批记录渲染成一个 PDF（每条记录从新的一页开始）；记录多时用后台任务");

        print.MapPost("/render-jobs", async (RenderPrintRequest request, PrintService service, CancellationToken cancellationToken) =>
                (await service.EnqueueAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult(job => Results.Accepted(null, job)))
            .WithName("EnqueuePrintJob")
            .WithSummary("提交后台打印任务，完成后在任务中心下载 PDF")
            .Produces<PrintJobDto>(StatusCodes.Status202Accepted);
    }

    private static IResult ToPdf(PrintDocument document) => Results.File(document.Content, PdfContentType, document.FileName);

    /// <summary>200 响应描述为内联的二进制内容，NSwag 据此生成返回 <c>FileResponse</c> 的客户端方法（同导出，ADR 0016 #10）。</summary>
    private static Task DescribeFileResponse(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.Responses?.TryGetValue("200", out var response) == true && response.Content is { } content)
        {
            content[PdfContentType] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
            };
        }

        return Task.CompletedTask;
    }
}
