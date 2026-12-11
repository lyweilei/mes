using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata.Views;

/// <summary>
/// 列表视图接口（F-K03，BE-112）：<c>/api/kernel/list-views/{objectCode}</c>。不单设功能权限：个人视图任何登录用户可存，
/// 公共视图在用例内检查 <c>kernel.listview.publish</c>；读取列表的权限由业务对象自己的列表接口把关。
/// </summary>
internal static class ListViewEndpoints
{
    public static void MapListViews(this RouteGroupBuilder kernel)
    {
        var views = kernel.MapGroup("/list-views/{objectCode}").WithTags("kernel");

        views.MapGet("", async (string objectCode, ListViewService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListListViews")
            .WithSummary("当前用户可见的列表视图（公共视图 + 本人的个人视图）")
            .Produces<List<ListViewDto>>();

        views.MapPost("", async (string objectCode, SaveListViewRequest request, ListViewService service, CancellationToken cancellationToken) =>
                (await service.CreateAsync(objectCode, request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"{MetadataExtensions.RoutePrefix}/list-views/{objectCode}/{created.Id}", created)))
            .WithName("CreateListView")
            .WithSummary("保存列表视图；公共视图需要发布权限")
            .Produces<ListViewDto>(StatusCodes.Status201Created);

        views.MapPut("/{id:guid}", async (string objectCode, Guid id, SaveListViewRequest request, ListViewService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(objectCode, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("UpdateListView")
            .WithSummary("修改列表视图")
            .Produces<ListViewDto>();

        views.MapDelete("/{id:guid}", async (string objectCode, Guid id, ListViewService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(objectCode, id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("DeleteListView")
            .WithSummary("删除列表视图")
            .Produces(StatusCodes.Status204NoContent);
    }
}
