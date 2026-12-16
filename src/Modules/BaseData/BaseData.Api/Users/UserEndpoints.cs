using BaseData.Application.Users;
using BaseData.Contracts.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Accounts;
using Platform.Kernel.Lists;
using Platform.Kernel.Web;

namespace BaseData.Api.Users;

/// <summary>
/// 用户接口（F-B09，BE-102），挂在 <c>/api/basedata</c> 下。所属部门是引用字段，内核 Schema 暂不支持预置引用字段（BE-110），
/// 与部门一样用带类型的 DTO（ADR 0026）。没有删除接口：有历史业务数据的用户只能停用（F-A06），换绑手机号见 BE-103（ADR 0045）。
/// </summary>
internal static class UserEndpoints
{
    public const string Resource = "/users";

    private const string Item = Resource + "/{id:guid}";

    public static void MapUsers(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource, async (string? keyword, Guid? departmentId, bool? isEnabled, int? page, int? pageSize, UserService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(
                new UserListQuery { Keyword = keyword, DepartmentId = departmentId, IsEnabled = isEnabled, Page = page ?? 1, PageSize = pageSize ?? 20 },
                cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserView)
            .WithName("ListUsers")
            .WithSummary("用户列表（分页；keyword 匹配账号 / 姓名 / 手机号，departmentId 只含直属）")
            .Produces<UserListResponse>();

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
            .WithSummary("单个用户")
            .Produces<UserDto>();

        endpoints.MapPost(Resource, async (SaveUserRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.UserCreate)
            .WithName("CreateUser")
            .WithSummary("新增用户（同时登记登录账号；不发送任何通知）")
            .Produces<UserDto>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveUserRequest request, UserService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UserUpdate)
            .WithName("UpdateUser")
            .WithSummary("修改用户（必须带回 version；账号、手机号不可改；停用即 isEnabled = false，停用后不能登录）")
            .Produces<UserDto>();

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
            .Produces<UserDto>();
    }
}
