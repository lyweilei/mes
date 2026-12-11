using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata.Forms;

/// <summary>
/// 表单设计接口（F-K02，BE-111）：<c>/api/kernel/business-objects/{objectCode}/forms</c>，权限 <c>kernel.form.manage</c>。
/// 用户拿到的表单 Schema 仍来自 <c>GET /api/kernel/form-schemas/{objectCode}</c>，由后端按角色选定设计后应用。
/// </summary>
internal static class FormDefinitionEndpoints
{
    public static void MapFormDefinitions(this RouteGroupBuilder kernel)
    {
        var forms = kernel.MapGroup("/business-objects/{objectCode}").WithTags("kernel");

        forms.MapGet("/forms", async (string objectCode, FormDefinitionService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FormManage)
            .WithName("ListFormDefinitions")
            .WithSummary("业务对象的全部表单设计，按创建顺序")
            .Produces<List<FormDefinitionDto>>();

        forms.MapGet("/forms/{id:guid}", async (string objectCode, Guid id, FormDefinitionService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(objectCode, id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FormManage)
            .WithName("GetFormDefinition")
            .WithSummary("单套表单设计")
            .Produces<FormDefinitionDto>();

        forms.MapPost("/forms", async (string objectCode, SaveFormDefinitionRequest request, FormDefinitionService service, CancellationToken cancellationToken) =>
                (await service.CreateAsync(objectCode, request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"{MetadataExtensions.RoutePrefix}/business-objects/{objectCode}/forms/{created.Id}", created)))
            .RequirePermission(KernelPermissions.FormManage)
            .WithName("CreateFormDefinition")
            .WithSummary("新增表单设计")
            .Produces<FormDefinitionDto>(StatusCodes.Status201Created);

        forms.MapPut("/forms/{id:guid}", async (string objectCode, Guid id, SaveFormDefinitionRequest request, FormDefinitionService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(objectCode, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FormManage)
            .WithName("UpdateFormDefinition")
            .WithSummary("修改表单设计")
            .Produces<FormDefinitionDto>();

        forms.MapDelete("/forms/{id:guid}", async (string objectCode, Guid id, FormDefinitionService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(objectCode, id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FormManage)
            .WithName("DeleteFormDefinition")
            .WithSummary("删除表单设计")
            .Produces(StatusCodes.Status204NoContent);
    }
}
