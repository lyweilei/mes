using BaseData.Application.Users;
using BaseData.Contracts.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Accounts;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Users;

/// <summary>
/// 用户接口（F-B09，BE-102），挂在 <c>/api/basedata</c> 下。新增 / 修改 / 读取 / 列表查询 / 导出是契约 §6、§7 的 Schema 记录接口
/// （所属部门是 <c>multiReference</c> 字段，ADR 0087）；候选、姓名解析、名额与换绑手机号是用户特有的接口。
/// 没有删除接口：有历史业务数据的用户只能停用（F-A06），换绑手机号见 BE-103（ADR 0045）。
/// </summary>
internal static class UserEndpoints
{
    public const string Resource = "/users";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    public static void MapUsers(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Query, async (ListQueryRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserView)
            .WithName("QueryUsers")
            .WithSummary("用户列表查询（筛选、排序、分页；只含数据范围内的用户；按所属部门筛选用 departmentIds 的 contains / in）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, UserObject.Code)
            .RequirePermission(BaseDataPermissions.UserExport)
            .WithName("ExportUsers")
            .WithSummary("导出用户（当前筛选结果，数据范围内，Excel）");

        endpoints.MapGet(Resource + "/lookup", async (string? keyword, int? page, int? pageSize, UserService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequireAuthorization()
            .WithName("LookupUsers")
            .WithSummary("用户候选项（只要登录；只含启用的用户；keyword 匹配姓名 / 账号；不受数据范围限制，只返回 ID、姓名与账号，供审批转交等选同事）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Resource + "/names", async (Guid[]? ids, UserService service, CancellationToken cancellationToken) =>
            (await service.GetNamesAsync(ids, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequireAuthorization()
            .WithName("GetUserNames")
            .WithSummary("按 ID 批量取用户姓名（只要登录；不限启用状态，已停用用户也能解析；不受数据范围限制，只返回 ID 与姓名；ids 重复传参，最多 100 个，超限 400；不存在或其他租户的 ID 不出现在结果里）")
            .Produces<UserNamesResponse>();

        endpoints.MapGet(Resource + "/quota", async (UserService service, CancellationToken cancellationToken) =>
            (await service.GetQuotaAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserView)
            .WithName("GetUserQuota")
            .WithSummary("启用用户数「已用 / 购买」（停用的用户不占名额；limit 为空表示不限制）")
            .Produces<UserQuotaDto>();

        endpoints.MapGet(Item, async (Guid id, UserService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserView)
            .WithName("GetUser")
            .WithSummary("单个用户（数据范围之外返回 404）")
            .Produces<RecordData>();

        endpoints.MapPost(Resource, async (SaveRecordRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.UserCreate)
            .WithName("CreateUser")
            .WithSummary("新增用户（同时登记登录账号、占用名额；不发送任何通知）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserUpdate)
            .WithName("UpdateUser")
            .WithSummary("修改用户（必须带回 version；账号、手机号不可改；停用即 status = disabled，停用后不能登录）")
            .Produces<RecordData>();

        endpoints.MapPost(Item + "/phone-change-codes", async (Guid id, SendPhoneChangeCodeRequest request, UserService service, HttpContext httpContext, CancellationToken cancellationToken) =>
            (await service.SendPhoneChangeCodeAsync(
                id,
                request,
                httpContext.Connection.RemoteIpAddress?.ToString(),
                httpContext.Request.Headers["X-Device-Id"].FirstOrDefault(),
                cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserUpdate)
            .WithName("SendUserPhoneChangeCode")
            .WithSummary("向新手机号发送换绑验证码（新号码已被占用返回 auth.phone.occupied；限流同登录验证码）")
            .Produces<PhoneCodeSent>();

        endpoints.MapPost(Item + "/phone", async (Guid id, ChangePhoneRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.ChangePhoneAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserUpdate)
            .WithName("ChangeUserPhone")
            .WithSummary("换绑手机号（必须带回 version 与新号码上的验证码；旧号码释放，换绑记入操作日志）")
            .Produces<RecordData>();
    }
}
