using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata;

/// <summary>列表 Schema 接口（BE-010，契约 §5）。列表查询接口由各模块按 <c>POST /api/{模块}/{资源}/query</c> 提供，转给 <see cref="IDynamicListService"/>。</summary>
internal static class ListSchemaEndpoints
{
    /// <summary><c>GET /api/kernel/list-schemas/{objectCode}</c>：按当前租户的字段清单产出列表 Schema，对象未登记返回 404。</summary>
    public static void MapListSchemas(this RouteGroupBuilder kernel) =>
        kernel.MapGet("/list-schemas/{objectCode}", async (string objectCode, IDynamicListService service, CancellationToken cancellationToken) =>
                (await service.GetSchemaAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetListSchema")
            .WithSummary("列表 Schema（列、筛选、排序、分页、导出）")
            .Produces<ListSchema>();
}
