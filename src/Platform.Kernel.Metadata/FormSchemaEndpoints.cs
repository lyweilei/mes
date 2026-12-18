using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata;

/// <summary>表单 Schema 接口（BE-009，契约 §4；BE-111 起按角色选定表单设计）：<c>GET /api/kernel/form-schemas/{objectCode}?mode=create|edit|view</c>。</summary>
internal static class FormSchemaEndpoints
{
    public static void MapFormSchemas(this IEndpointRouteBuilder group) =>
        group.MapGet("/form-schemas/{objectCode}", async (
                string objectCode, string? mode, IBusinessObjectRegistry registry, IObjectFieldProvider fieldProvider, IFieldAccessProvider fieldAccess, IFormLayoutProvider layouts, ITenantContext tenantContext, INumberingService? numbering, CancellationToken cancellationToken) =>
            (await GetAsync(objectCode, mode, registry, fieldProvider, fieldAccess, layouts, tenantContext, cancellationToken, numbering).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetFormSchema")
            .WithSummary("表单 Schema（mode：create / edit / view），每次返回最新 revision")
            .Produces<FormSchema>();

    internal static async Task<Result<FormSchema>> GetAsync(
        string objectCode, string? mode, IBusinessObjectRegistry registry, IObjectFieldProvider fieldProvider, IFieldAccessProvider fieldAccess, IFormLayoutProvider layouts, ITenantContext tenantContext, CancellationToken cancellationToken, INumberingService? numbering = null)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (ParseMode(mode) is not { } formMode)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: "mode 必须是 create、edit 或 view");
        }

        var schema = await ObjectFormSchema.BuildAsync(objectCode, formMode, registry, fieldProvider, fieldAccess, layouts, cancellationToken).ConfigureAwait(false);
        if (schema is null)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        return formMode == FormMode.Create ? await MarkCodeRequiredWhenManualAsync(schema, objectCode, numbering, cancellationToken).ConfigureAwait(false) : schema;
    }

    /// <summary>
    /// 编码方式是手工输入的对象，新建表单的编码字段标为必填（服务端本来就要求提交编码，这里让表单上有 * 提示）；
    /// 自动生成时编码留空，不标。对象没有声明编码规则、没有 <c>code</c> 字段，或字段已只读（字段权限）时原样返回。
    /// </summary>
    private static async Task<FormSchema> MarkCodeRequiredWhenManualAsync(FormSchema schema, string objectCode, INumberingService? numbering, CancellationToken cancellationToken)
    {
        const string codeKey = "code";
        if (numbering is null || !schema.Fields.Any(field => field.Key == codeKey && field.Readonly != true && field.Required != true))
        {
            return schema;
        }

        var mode = await numbering.GetModeAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return mode.IsSuccess && mode.Value == NumberingMode.Manual
            ? schema with { Fields = [.. schema.Fields.Select(field => field.Key == codeKey ? field with { Required = true } : field)] }
            : schema;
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
