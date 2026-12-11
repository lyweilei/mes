using BaseData.Application.Units;
using BaseData.Contracts.Units;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Lists;
using Platform.Kernel.Web;

namespace BaseData.Api.Units;

/// <summary>计量单位接口（F-B01，BE-113），挂在 <c>/api/basedata</c> 下。列表是租户的全部单位（数据量小，不分页）。</summary>
internal static class UnitEndpoints
{
    public const string Resource = "/units";

    private const string Item = Resource + "/{id:guid}";

    private const string Lookup = Resource + "/lookup";

    public static void MapUnits(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource, async (UnitService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("ListUnits")
            .WithSummary("计量单位列表（全部单位，按编码排序）")
            .Produces<UnitListResponse>();

        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, UnitService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("LookupUnits")
            .WithSummary("计量单位候选项（只含启用的单位；引用字段 lookupUrl：keyword / page / pageSize）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, UnitService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("GetUnit")
            .WithSummary("单个计量单位")
            .Produces<UnitDto>();

        endpoints.MapPost(Resource, async (SaveUnitRequest request, UnitService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.UnitCreate)
            .WithName("CreateUnit")
            .WithSummary("新增计量单位")
            .Produces<UnitDto>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveUnitRequest request, UnitService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitUpdate)
            .WithName("UpdateUnit")
            .WithSummary("修改计量单位（必须带回 version；编码不可改；精度与取舍规则修改只影响之后的录入与计算）")
            .Produces<UnitDto>();

        endpoints.MapDelete(Item, async (Guid id, UnitService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitDelete)
            .WithName("DeleteUnit")
            .WithSummary("删除计量单位（被物料使用时不可删除，请停用）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
