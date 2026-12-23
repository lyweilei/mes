using System.Security.Claims;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Identity.Operators;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;
using Platform.TenantManagement.Usage;

namespace Platform.TenantManagement;

/// <summary>
/// 运营后台的租户接口（BE-402，PRD F-O01），挂在 <c>/ops-api/tenants</c>，需要运营账号（<c>ops.operator</c>）。
/// 运营令牌不带租户，这些接口读写的是平台层租户记录，不访问任何租户的业务数据。
/// </summary>
public static class TenantEndpoints
{
    public const string RoutePrefix = "/ops-api";

    /// <summary>映射租户开通相关接口。</summary>
    public static IEndpointConventionBuilder MapTenantManagement(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(RoutePrefix)
            .RequireAuthorization(OperatorPolicies.Operator)
            .WithTags("ops-tenants")
            .ExemptFromTenantIsolation("租户记录属于平台层，运营令牌不带租户，不访问任何租户的业务数据");

        group.MapGet("/modules", (TenantService tenants) => Results.Ok(tenants.AvailableModules()))
            .WithName("ListAvailableModules")
            .WithSummary("可开通的模块")
            .Produces<IReadOnlyList<AvailableModuleDto>>();

        group.MapGet("/tenants", ListAsync)
            .WithName("ListTenants")
            .WithSummary("租户列表")
            .Produces<TenantPage<TenantListItemDto>>();

        group.MapPost("/tenants/business-license", UploadLicenseAsync)
            .WithName("UploadTenantBusinessLicense")
            .WithSummary("上传营业执照（可选，jpg / png / pdf，10MB 内）：返回文件键，随新建租户请求提交")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<BusinessLicenseUploaded>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/tenants/{id:guid}/business-license", GetLicenseAsync)
            .WithName("GetTenantBusinessLicense")
            .WithSummary("营业执照下载地址（短时有效的预签名地址）")
            .Produces<BusinessLicenseLink>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/tenants", CreateAsync)
            .WithName("CreateTenant")
            .WithSummary("新建租户并开通：建租户、创建管理员、导入配置包、初始化各模块预置数据；失败可经重试接口继续")
            .Produces<TenantDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/tenants/{id:guid}", GetAsync)
            .WithName("GetTenant")
            .WithSummary("租户详情与开通进度")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/tenants/{id:guid}/provision", ProvisionAsync)
            .WithName("RetryTenantProvision")
            .WithSummary("重试开通：只执行未成功的步骤，不产生重复数据")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/tenants/{id:guid}/extend", ExtendAsync)
            .WithName("ExtendTenant")
            .WithSummary("延期：把有效期改成更晚的时间（已停用的租户延期后仍需重新开启）")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/tenants/{id:guid}/disable", DisableAsync)
            .WithName("DisableTenant")
            .WithSummary("停用租户：所有用户无法登录，已登录的会话立即失效，数据保留")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/tenants/{id:guid}/enable", EnableAsync)
            .WithName("EnableTenant")
            .WithSummary("重新开启租户：恢复后数据与配置不变；已过有效期与宽限期的须先延期")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("/tenants/{id:guid}/modules", UpdateModulesAsync)
            .WithName("UpdateTenantModules")
            .WithSummary("设置租户开通的模块：整体替换，即时生效；新增的模块执行开通钩子，未开通的模块菜单隐藏、接口拒绝")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/tenants/{id:guid}/sync-init-data", SyncInitDataAsync)
            .WithName("SyncTenantInitData")
            .WithSummary("补齐预置数据：对已开通的租户重新执行各模块的开通钩子（幂等），已有数据不覆盖")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/tenants/sync-init-data", SyncAllInitDataAsync)
            .WithName("SyncAllTenantsInitData")
            .WithSummary("发版后批量补齐所有已开通租户的预置数据：单个租户失败不影响其他租户，失败原因逐个返回")
            .Produces<SyncInitDataResult>();

        group.MapPut("/tenants/{id:guid}/features", UpdateFeaturesAsync)
            .WithName("UpdateTenantFeatures")
            .WithSummary("设置租户的功能开关：整体替换，即时生效，用于灰度新功能，与收费无关")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/tenants/{id:guid}/user-limit", UpdateUserLimitAsync)
            .WithName("UpdateTenantUserLimit")
            .WithSummary("调整租户购买的启用用户数：即时生效；调到已启用人数以下不动现有用户，降回上限以内前不能新增或启用用户")
            .Produces<TenantDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapConfigPackages();
        group.MapTenantUsage();

        return group;
    }

    private static async Task<IResult> UpdateModulesAsync(Guid id, UpdateTenantModulesRequest? request, HttpContext httpContext, TenantSubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await subscriptions.UpdateModulesAsync(actorId, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> SyncInitDataAsync(Guid id, HttpContext httpContext, TenantSubscriptionService subscriptions, CancellationToken cancellationToken) =>
        ActorIdOf(httpContext) is not { } actorId
            ? new AppError(AuthErrors.SessionExpired).ToHttpResult()
            : (await subscriptions.SyncInitDataAsync(actorId, id, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> SyncAllInitDataAsync(HttpContext httpContext, TenantSubscriptionService subscriptions, CancellationToken cancellationToken) =>
        ActorIdOf(httpContext) is not { } actorId
            ? new AppError(AuthErrors.SessionExpired).ToHttpResult()
            : Results.Ok(await subscriptions.SyncAllInitDataAsync(actorId, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> UpdateUserLimitAsync(Guid id, UpdateTenantUserLimitRequest? request, HttpContext httpContext, TenantSubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await subscriptions.UpdateUserLimitAsync(actorId, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> UpdateFeaturesAsync(Guid id, UpdateTenantFeaturesRequest? request, HttpContext httpContext, TenantSubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await subscriptions.UpdateFeaturesAsync(actorId, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> ExtendAsync(Guid id, ExtendTenantRequest? request, HttpContext httpContext, TenantLifecycleService lifecycle, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return request is null
            ? new AppError(CommonErrors.RequestInvalid).ToHttpResult()
            : (await lifecycle.ExtendAsync(actorId, id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> DisableAsync(Guid id, HttpContext httpContext, TenantLifecycleService lifecycle, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return (await lifecycle.DisableAsync(actorId, id, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> EnableAsync(Guid id, HttpContext httpContext, TenantLifecycleService lifecycle, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return (await lifecycle.EnableAsync(actorId, id, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> UploadLicenseAsync(IFormFile? file, BusinessLicenseStore licenses, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return new AppError(TenantErrors.LicenseFileInvalid).ToHttpResult();
        }

        await using var stream = file.OpenReadStream();
        return (await licenses.UploadAsync(file.FileName, file.Length, stream, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> GetLicenseAsync(Guid id, BusinessLicenseStore licenses, CancellationToken cancellationToken) =>
        (await licenses.GetLinkAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> ListAsync(string? keyword, string? status, int? page, int? pageSize, TenantService tenants, CancellationToken cancellationToken) =>
        Results.Ok(await tenants.ListAsync(keyword, status, page, pageSize, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateAsync(CreateTenantRequest? request, HttpContext httpContext, TenantService tenants, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        if (request is null)
        {
            return new AppError(CommonErrors.RequestInvalid).ToHttpResult();
        }

        var result = await tenants.CreateAsync(actorId, request, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.Created($"{RoutePrefix}/tenants/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> GetAsync(Guid id, TenantService tenants, CancellationToken cancellationToken) =>
        (await tenants.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> ProvisionAsync(Guid id, HttpContext httpContext, TenantService tenants, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return (await tenants.ProvisionAsync(actorId, id, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static Guid? ActorIdOf(HttpContext httpContext) =>
        Guid.TryParse(httpContext.User.FindFirstValue("sub"), out var id) ? id : null;
}
