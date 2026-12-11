using BaseData.Application.MaterialCategories;
using BaseData.Contracts.MaterialCategories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Lists;
using Platform.Kernel.Web;

namespace BaseData.Api.MaterialCategories;

/// <summary>
/// 物料分类接口（F-B02，BE-114），挂在 <c>/api/basedata</c> 下。上级分类是引用字段，内核 Schema 暂不支持预置引用字段（BE-110），
/// 因此与部门一样用带类型的 DTO（ADR 0030）。列表是租户的全部分类（平铺），前端按 <c>parentId</c> 组树。
/// </summary>
internal static class MaterialCategoryEndpoints
{
    public const string Resource = "/material-categories";

    private const string Item = Resource + "/{id:guid}";

    private const string Lookup = Resource + "/lookup";

    public static void MapMaterialCategories(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource, async (MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("ListMaterialCategories")
            .WithSummary("物料分类列表（全部分类，平铺；按 parentId 组树）")
            .Produces<MaterialCategoryListResponse>();

        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("LookupMaterialCategories")
            .WithSummary("物料分类候选项（引用字段 lookupUrl：keyword / page / pageSize）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("GetMaterialCategory")
            .WithSummary("单个物料分类")
            .Produces<MaterialCategoryDto>();

        endpoints.MapPost(Resource, async (SaveMaterialCategoryRequest request, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.MaterialCategoryCreate)
            .WithName("CreateMaterialCategory")
            .WithSummary("新增物料分类（编码按编码规则自动生成或手工输入）")
            .Produces<MaterialCategoryDto>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveMaterialCategoryRequest request, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryUpdate)
            .WithName("UpdateMaterialCategory")
            .WithSummary("修改物料分类（必须带回 version；编码不可改）")
            .Produces<MaterialCategoryDto>();

        endpoints.MapDelete(Item, async (Guid id, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryDelete)
            .WithName("DeleteMaterialCategory")
            .WithSummary("删除物料分类（有子分类或物料时不可删除）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
