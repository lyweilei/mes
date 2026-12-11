using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Numbering;

/// <summary>编码规则配置接口（F-K04），挂在 <c>/api/kernel/numbering</c> 下。读取需 <c>kernel.numbering.view</c>，保存需 <c>kernel.numbering.manage</c>。</summary>
internal static class NumberingEndpoints
{
    public static void MapNumbering(this IEndpointRouteBuilder kernel)
    {
        var numbering = kernel.MapGroup("/numbering").RequireAuthorization();

        numbering.MapGet("/objects", async (NumberingRuleService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NumberingView)
            .WithName("ListNumberingObjects")
            .WithSummary("可配置编码规则的对象及其当前规则（未配置的显示对象默认规则）")
            .Produces<List<NumberingObjectDto>>();

        numbering.MapGet("/objects/{objectCode}", async (string objectCode, NumberingRuleService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NumberingView)
            .WithName("GetNumberingObject")
            .WithSummary("单个对象的编码规则")
            .Produces<NumberingObjectDto>();

        numbering.MapPut("/objects/{objectCode}/rule", async (string objectCode, SaveNumberingRuleRequest request, NumberingRuleService service, CancellationToken cancellationToken) =>
                (await service.SaveAsync(objectCode, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NumberingManage)
            .WithName("SaveNumberingRule")
            .WithSummary("保存编码规则（只影响之后新建的单据；已保存过的规则必须带回 version）")
            .Produces<NumberingObjectDto>();

        numbering.MapPost("/objects/{objectCode}/preview", async (string objectCode, PreviewNumberingRequest request, NumberingRuleService service, CancellationToken cancellationToken) =>
                (await service.PreviewAsync(objectCode, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NumberingView)
            .WithoutIdempotency("预览只读，不占号，重复请求应返回当前结果（ADR 0018）")
            .WithName("PreviewNumbering")
            .WithSummary("预览下一个编码（可用未保存的规则草稿；不占号）")
            .Produces<NumberingPreviewDto>();
    }
}
