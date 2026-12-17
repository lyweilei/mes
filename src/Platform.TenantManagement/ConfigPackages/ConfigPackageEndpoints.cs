using System.Security.Claims;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Errors;
using Platform.Kernel.Web;

namespace Platform.TenantManagement.ConfigPackages;

/// <summary>
/// 运营后台的配置包接口（BE-406，PRD F-O05），挂在 <c>/ops-api/config-packages</c>。继承 <see cref="TenantEndpoints"/> 的运营账号授权与跨租户豁免：
/// 运营令牌不带租户，这里读写平台层的包记录；读写租户配置时服务端为目标租户另开作用域，由内核各能力在租户隔离下执行。
/// </summary>
internal static class ConfigPackageEndpoints
{
    public static void MapConfigPackages(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/config-packages", ListAsync)
            .WithName("ListConfigPackages")
            .WithSummary("配置包列表；templates=true 只看已发布的行业模板")
            .Produces<IReadOnlyList<ConfigPackageListItemDto>>();

        group.MapPost("/config-packages/export", ExportAsync)
            .WithName("ExportConfigPackage")
            .WithSummary("把租户当前配置导出为配置包的新版本（字段、表单、列表视图、编码规则、审批流、角色权限、打印模板、通知规则；不含业务数据）")
            .Produces<ConfigPackageDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/config-packages/upload", UploadAsync)
            .WithName("UploadConfigPackage")
            .WithSummary("上传此前下载的配置包内容作为新版本；格式版本高于本系统支持的返回 ops.config_package.version_incompatible")
            .Produces<ConfigPackageDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/config-packages/{id:guid}", GetAsync)
            .WithName("GetConfigPackage")
            .WithSummary("配置包详情：版本列表与最近的导入记录")
            .Produces<ConfigPackageDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/config-packages/{id:guid}/versions/{version:int}/content", GetContentAsync)
            .WithName("DownloadConfigPackageVersion")
            .WithSummary("下载某个版本的包内容（JSON 文件）")
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/config-packages/{id:guid}/versions/{version:int}/diff", DiffAsync)
            .WithName("DiffConfigPackage")
            .WithSummary("导入前的差异对比：逐项列出对目标租户是新建、覆盖还是相同；不修改任何数据")
            .Produces<ConfigDiffDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/config-packages/{id:guid}/versions/{version:int}/apply", ApplyAsync)
            .WithName("ApplyConfigPackage")
            .WithSummary("确认差异后导入租户：只新建与覆盖，不删除目标里包没有的配置；预览之后目标或包变了返回 ops.config_package.diff_stale")
            .Produces<ConfigApplyDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/config-packages/{id:guid}/publish", PublishAsync)
            .WithName("PublishConfigPackage")
            .WithSummary("发布为行业模板：开通租户时可按包代码选用这个版本；省略版本取最新版本")
            .Produces<ConfigPackageDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/config-packages/{id:guid}/unpublish", UnpublishAsync)
            .WithName("UnpublishConfigPackage")
            .WithSummary("取消发布：之后开通租户不能再选用；已开通的租户不受影响")
            .Produces<ConfigPackageDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> ListAsync(bool? templates, ConfigPackageService packages, CancellationToken cancellationToken) =>
        Results.Ok(await packages.ListAsync(templates == true, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> GetAsync(Guid id, ConfigPackageService packages, CancellationToken cancellationToken) =>
        (await packages.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> GetContentAsync(Guid id, int version, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        var content = await packages.GetContentAsync(id, version, cancellationToken).ConfigureAwait(false);
        return content.IsFailure ? content.Error.ToHttpResult() : Results.Content(content.Value, "application/json");
    }

    private static async Task<IResult> ExportAsync(ExportConfigPackageRequest? request, HttpContext httpContext, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        if (request is null)
        {
            return new AppError(CommonErrors.RequestInvalid).ToHttpResult();
        }

        var result = await packages.ExportAsync(actorId, request, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.Created($"{TenantEndpoints.RoutePrefix}/config-packages/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> UploadAsync(UploadConfigPackageRequest? request, HttpContext httpContext, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        if (request is null)
        {
            return new AppError(CommonErrors.RequestInvalid).ToHttpResult();
        }

        var result = await packages.UploadAsync(actorId, request, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.Created($"{TenantEndpoints.RoutePrefix}/config-packages/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> DiffAsync(Guid id, int version, ConfigDiffRequest? request, ConfigPackageService packages, CancellationToken cancellationToken) =>
        request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await packages.DiffAsync(id, version, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> ApplyAsync(Guid id, int version, ApplyConfigPackageRequest? request, HttpContext httpContext, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await packages.ApplyAsync(actorId, id, version, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> PublishAsync(Guid id, PublishConfigPackageRequest? request, HttpContext httpContext, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return (await packages.PublishAsync(actorId, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> UnpublishAsync(Guid id, HttpContext httpContext, ConfigPackageService packages, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return (await packages.UnpublishAsync(actorId, id, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static Guid? ActorIdOf(HttpContext httpContext) =>
        Guid.TryParse(httpContext.User.FindFirstValue("sub"), out var id) ? id : null;
}
