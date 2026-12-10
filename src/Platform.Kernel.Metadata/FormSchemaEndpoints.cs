using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata;

/// <summary>表单 Schema 接口（BE-009，契约 §4）：<c>GET /api/kernel/form-schemas/{objectCode}?mode=create|edit|view</c>。</summary>
internal static class FormSchemaEndpoints
{
    public static void MapFormSchemas(this IEndpointRouteBuilder group) =>
        group.MapGet("/form-schemas/{objectCode}", async (
                string objectCode, string? mode, IObjectFieldProvider fieldProvider, ITenantContext tenantContext, CancellationToken cancellationToken) =>
            (await GetAsync(objectCode, mode, fieldProvider, tenantContext, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetFormSchema")
            .WithSummary("表单 Schema（mode：create / edit / view），每次返回最新 revision")
            .Produces<FormSchema>();

    internal static async Task<Result<FormSchema>> GetAsync(
        string objectCode, string? mode, IObjectFieldProvider fieldProvider, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (ParseMode(mode) is not { } formMode)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: "mode 必须是 create、edit 或 view");
        }

        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return fields is null ? AppError.NotFound($"业务对象 {objectCode} 未登记") : FormSchemaBuilder.Build(fields, formMode);
    }

    /// <summary>契约中的模式名，区分大小写。</summary>
    private static FormMode? ParseMode(string? mode) => mode switch
    {
        "create" => FormMode.Create,
        "edit" => FormMode.Edit,
        "view" => FormMode.View,
        _ => null,
    };
}
