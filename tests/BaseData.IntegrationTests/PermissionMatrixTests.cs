using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Web;

namespace BaseData.IntegrationTests;

/// <summary>
/// 权限测试（QA-101）：在 <see cref="PermissionApiTests"/> 的基础上补三类系统性验证——
/// ① 全部接口：每个声明了功能权限的接口，缺这一项就一律 403，只有这一项就不是 403（按钮级权限的接口层兜底，新接口自动纳入）；
/// ② 数据权限：一个用户属于多个部门时，范围取并集；
/// ③ 字段权限：只读字段在新增、修改（含自定义字段）时由接口层拒绝，隐藏字段不能被写入。
/// </summary>
public partial class PermissionMatrixTests(BaseDataHostFixture fixture)
{
    private const string Roles = "/api/kernel/roles";
    private const string Users = "/api/basedata/users";
    private const string Departments = "/api/basedata/departments";
    private const string Materials = "/api/basedata/materials";

    private static readonly string[] _departmentWrite = ["basedata.department.view", "basedata.department.update", "basedata.department.delete"];
    private static readonly string[] _userAndDepartmentView = ["basedata.user.view", "basedata.department.view"];
    private static readonly string[] _userView = ["basedata.user.view"];
    private static readonly string[] _materialEdit = ["basedata.material.view", "basedata.material.create", "basedata.material.update"];

    /// <summary>
    /// 探测请求体：覆盖各接口常见的必填成员（记录保存的 <c>values</c>、并发 <c>version</c>、名称等），让请求能通过模型绑定走到权限过滤器；
    /// 绑定失败（400）发生在端点过滤器之前，是框架行为，不属于权限判断。
    /// </summary>
    private static readonly object _probeBody = new { values = new { }, version = 0, name = "probe", userIds = Array.Empty<Guid>(), permissions = Array.Empty<string>() };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryPermissionGuardedEndpoint_RejectsUserWithoutThatPermission_AndLetsHolderThrough()
    {
        var endpoints = GuardedEndpoints();
        endpoints.ShouldNotBeEmpty();
        var allCodes = endpoints.Select(endpoint => endpoint.Code).Distinct().Order(StringComparer.Ordinal).ToArray();

        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var user = await CreateUserAsync(setup, "matrix");
        var role = await SendAsync(setup, HttpMethod.Post, Roles, new { name = "矩阵", defaultScope = "all", permissions = allCodes });
        await SetUsersAsync(setup, role, user);
        using var client = fixture.CreateClient(tenantId, user, enforcePermissions: true);

        var failures = new List<string>();
        foreach (var code in allCodes)
        {
            var guarded = endpoints.Where(endpoint => endpoint.Code == code).ToArray();

            // 拥有除 code 以外的全部权限：该权限守卫的接口必须 403
            role = await UpdateRoleAsync(setup, role, [.. allCodes.Where(other => other != code)]);
            foreach (var endpoint in guarded)
            {
                using var response = await SendEndpointAsync(client, endpoint);
                if (!await IsDeniedAsync(response))
                {
                    failures.Add($"缺少 {code} 时 {endpoint} 返回 {(int)response.StatusCode}，应为 403 perm.function.denied");
                }
            }

            // 只拥有 code：不得被功能权限拦下（其余状态码取决于请求内容，不在此验证）
            role = await UpdateRoleAsync(setup, role, [code]);
            foreach (var endpoint in guarded)
            {
                using var response = await SendEndpointAsync(client, endpoint);
                if (await IsDeniedAsync(response))
                {
                    failures.Add($"拥有 {code} 时 {endpoint} 仍返回 403 perm.function.denied");
                }
            }
        }

        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryEndpointThatTouchesTenantData_HasAFunctionPermission_OrIsExplicitlyExempt()
    {
        // 登录、会话、本人资料等只依赖登录态的接口在此白名单；其余 /api 下的接口都必须声明功能权限，新接口漏写即失败
        var unguarded = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .Where(endpoint => endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>() is null)
            .Select(endpoint => $"{Methods(endpoint)} {endpoint.RoutePattern.RawText}")
            .Where(route => !_loginOnlyPrefixes.Any(prefix => route.Contains(prefix, StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        unguarded.ShouldBeEmpty("以下接口没有 RequirePermission，也不在仅需登录的白名单中：" + Environment.NewLine + string.Join(Environment.NewLine, unguarded));
    }

    [Fact]
    public async Task DataScope_UserInSeveralDepartments_SeesTheUnionOfThem()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var d1 = await CreateDepartmentAsync(setup, "D1");
        var d2 = await CreateDepartmentAsync(setup, "D2");
        var d3 = await CreateDepartmentAsync(setup, "D3");
        var multi = await CreateUserAsync(setup, "multi", d1, d2);
        await CreateUserAsync(setup, "in-d1", d1);
        await CreateUserAsync(setup, "in-d2", d2);
        await CreateUserAsync(setup, "in-d3", d3);
        var role = await SendAsync(setup, HttpMethod.Post, Roles, new { name = "部门", defaultScope = "department", permissions = _userAndDepartmentView });
        await SetUsersAsync(setup, role, multi);
        using var client = fixture.CreateClient(tenantId, multi, enforcePermissions: true);

        (await AccountsAsync(client)).ShouldBe(["in-d1", "in-d2", "multi"]);
        var departments = await client.GetFromJsonAsync<JsonObject>(Departments, CancellationToken);
        departments!["items"]!.AsArray().Select(item => item!["code"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["D1", "D2"]);
        using var outside = await client.GetAsync($"{Departments}/{d3}", CancellationToken);
        outside.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // 记录接口同样受数据范围限制：列表查询、候选项、导出看不到范围外的部门，范围外的修改 / 删除按「不存在」处理
        using var query = await client.PostAsJsonAsync(Departments + "/query", new { pageSize = 100 }, CancellationToken);
        (await query.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["items"]!.AsArray()
            .Select(item => item!["values"]!["code"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["D1", "D2"]);
        var lookup = await client.GetFromJsonAsync<JsonObject>(Departments + "/lookup", CancellationToken);
        lookup!["total"]!.GetValue<long>().ShouldBe(2);
    }

    [Fact]
    public async Task DataScope_DepartmentWriteOutsideScope_IsNotFound()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var d1 = await CreateDepartmentAsync(setup, "D1");
        var d2 = await CreateDepartmentAsync(setup, "D2");
        var member = await CreateUserAsync(setup, "member", d1);
        var role = await SendAsync(setup, HttpMethod.Post, Roles, new { name = "部门维护", defaultScope = "department", permissions = _departmentWrite });
        await SetUsersAsync(setup, role, member);
        using var client = fixture.CreateClient(tenantId, member, enforcePermissions: true);

        using var update = await client.PutAsJsonAsync($"{Departments}/{d2}", new { values = new { code = "D2", name = "越权" }, version = 1 }, CancellationToken);
        update.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var delete = await client.DeleteAsync($"{Departments}/{d2}", CancellationToken);
        delete.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var ownUpdate = await client.GetAsync($"{Departments}/{d1}", CancellationToken);
        ownUpdate.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DataScope_UserInSeveralDepartments_WithChildren_UnionsEachSubtree_AndIgnoresAnUnrelatedBranch()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var a = await CreateDepartmentAsync(setup, "A");
        var a1 = await CreateDepartmentAsync(setup, "A-1", a);
        var b = await CreateDepartmentAsync(setup, "B");
        var b1 = await CreateDepartmentAsync(setup, "B-1", b);
        var c = await CreateDepartmentAsync(setup, "C");
        var head = await CreateUserAsync(setup, "head", a, b);
        await CreateUserAsync(setup, "a-kid", a1);
        await CreateUserAsync(setup, "b-kid", b1);
        await CreateUserAsync(setup, "c-user", c);
        var role = await SendAsync(setup, HttpMethod.Post, Roles, new { name = "含下级", defaultScope = "department_and_children", permissions = _userView });
        await SetUsersAsync(setup, role, head);
        using var client = fixture.CreateClient(tenantId, head, enforcePermissions: true);

        (await AccountsAsync(client)).ShouldBe(["a-kid", "b-kid", "head"]);
    }

    [Fact]
    public async Task FieldRules_ReadonlyFields_AreRejectedOnCreateAndUpdate_IncludingCustomFields()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        await SendAsync(setup, HttpMethod.Post, "/api/kernel/business-objects/basedata.material/fields", new { code = "customer_no", type = "text", name = "客户料号" });
        var user = await CreateUserAsync(setup, "editor");
        var unit = await MaterialTestData.UnitAsync(setup, CancellationToken);
        var existing = await SendAsync(setup, HttpMethod.Post, Materials, new { values = new { code = "M-1", name = "螺丝", materialType = "self_made", uomId = unit, ext = new { customer_no = "C-1" } } });
        var role = await SendAsync(
            setup,
            HttpMethod.Post,
            Roles,
            new
            {
                name = "只读字段",
                defaultScope = "all",
                permissions = _materialEdit,
                fieldRules = new object[]
                {
                    new { objectCode = "basedata.material", fieldKey = "spec", access = "readonly" },
                    new { objectCode = "basedata.material", fieldKey = "ext.customer_no", access = "readonly" },
                    new { objectCode = "basedata.material", fieldKey = "status", access = "hidden" },
                },
            });
        await SetUsersAsync(setup, role, user);
        using var client = fixture.CreateClient(tenantId, user, enforcePermissions: true);

        // 新增：写只读的预置字段、只读的自定义字段、隐藏字段，都在接口层被拒
        foreach (var values in new object[]
        {
            new { code = "M-2", name = "新", materialType = "self_made", uomId = unit, spec = "M6" },
            new { code = "M-3", name = "新", materialType = "self_made", uomId = unit, ext = new { customer_no = "C-9" } },
            new { code = "M-4", name = "新", materialType = "self_made", uomId = unit, status = "active" },
        })
        {
            using var response = await client.PostAsJsonAsync(Materials, new { values }, CancellationToken);
            await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        }

        // 修改：同样被拒；没有触碰受限字段的新增、修改照常成功
        var id = existing["id"]!.GetValue<Guid>();
        var version = existing["version"]!.GetValue<long>();
        foreach (var values in new object[] { new { spec = "M8" }, new { ext = new { customer_no = "C-2" } } })
        {
            using var response = await client.PutAsJsonAsync($"{Materials}/{id}", new { version, values }, CancellationToken);
            await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        }

        using var created = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-5", name = "新", materialType = "self_made", uomId = unit } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        using var updated = await client.PutAsJsonAsync($"{Materials}/{id}", new { version, values = new { name = "螺丝-改" } }, CancellationToken);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(CancellationToken));

        // 只读字段保持原值
        var fetched = await setup.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", CancellationToken);
        fetched!["values"]!["ext"]!["customer_no"]!.GetValue<string>().ShouldBe("C-1");
    }

    private static readonly string[] _loginOnlyPrefixes =
    [
        "/api/auth/",
        "GET /api/kernel/business-objects", // 字段清单（只读元数据，渲染表单 / 列表 / 日志字段名都要用）；增删改字段另有 kernel.field.manage
        "/api/kernel/menus",
        "GET /api/kernel/features", // 当前租户已开启的功能开关键，只读，前端据此显示灰度功能入口（BE-403）
        "/api/kernel/permissions/me",
        "/api/kernel/form-schemas",
        "/api/kernel/list-schemas",
        "/api/kernel/list-views",
        "/api/kernel/reference-targets",
        "/api/kernel/attachments",
        "/api/kernel/messages", // 消息中心：只读写自己的消息；含实时连接（BE-203）
        "/api/kernel/jobs", // 任务中心：只读写自己提交的任务，别人的任务 ID 按不存在处理（BE-301，ADR 0068 #11）
        "GET /api/kernel/print/objects/{objectCode}/templates", // 选模板：权限随对象在用例里判定（对象声明的打印权限），模板设计接口另有 kernel.print_template.manage（BE-302）
        "/api/kernel/print/render", // 打印与后台打印（render、render-jobs）：同上，打印权限由对象声明，数据范围由数据源过滤（BE-302）
        "/api/kernel/imports", // 导入（对象清单、下载模板、上传导入）：权限随对象在用例里判定（对象声明的导入权限），数据范围与字段权限同新建（BE-303）
        "/api/kernel/approval/tasks", // 审批办理：待办必须属于当前用户，办理不看功能权限（BE-206）
        "/api/kernel/approval/instances", // 发起人 / 经手人 / 有 kernel.approval.view 者可看进度，撤回只限发起人
        "/api/basedata/material-categories/lookup",
        "/api/basedata/units/lookup",
        "/api/basedata/users/quota",
        "/api/basedata/users/lookup", // 启用用户的 ID / 姓名 / 账号候选，供审批转交等选同事；转交接口本身只要求任务属于自己，不应再要求用户查看权限（ADR 0066）
        "/api/basedata/users/names", // 按 ID 解析姓名（含已停用用户），供审批 / 日志页显示发起人、经手人；只返回 ID 与姓名，审批人通常没有用户查看权限（ADR 0067）
        "/api/basedata/me/departments", // 当前用户自己所属的启用部门，供提交审批选部门；只读自己的归属，不要求部门查看权限（ADR 0065）
    ];

    private sealed record GuardedEndpoint(string Code, HttpMethod Method, string Path)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    private List<GuardedEndpoint> GuardedEndpoints()
    {
        var result = new List<GuardedEndpoint>();
        foreach (var endpoint in fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var required = endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>();
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
            if (required is null || methods is null || endpoint.RoutePattern.RawText is not { } template)
            {
                continue;
            }

            var path = RouteParameter().Replace(template, _ => Guid.CreateVersion7().ToString());
            result.AddRange(methods.Select(method => new GuardedEndpoint(required.Code, new HttpMethod(method), path)));
        }

        return result;
    }

    private static string Methods(RouteEndpoint endpoint) =>
        string.Join('|', endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []);

    private static async Task<HttpResponseMessage> SendEndpointAsync(HttpClient client, GuardedEndpoint endpoint)
    {
        using var request = new HttpRequestMessage(endpoint.Method, endpoint.Path);
        if (endpoint.Method != HttpMethod.Get && endpoint.Method != HttpMethod.Delete)
        {
            request.Content = JsonContent.Create(_probeBody);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    private static async Task<bool> IsDeniedAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            return false;
        }

        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        return body.Contains("perm.function.denied", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<Guid> ProvisionAsync()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        return tenantId;
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, params Guid[] departmentIds)
    {
        using var response = await client.PostAsJsonAsync(Users, new { account, name = account, phone = UniquePhone(), departmentIds }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<Guid> CreateDepartmentAsync(HttpClient client, string code, Guid? parentId = null)
    {
        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code, name = code, parentId } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<List<string>> AccountsAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonObject>(Users + "?pageSize=100", CancellationToken);
        return [.. list!["items"]!.AsArray().Select(user => user!["account"]!.GetValue<string>()).Where(account => account != "admin").Order(StringComparer.Ordinal)];
    }

    /// <summary>创建（POST）、成功即返回响应体；用于准备数据。</summary>
    private static async Task<JsonObject> SendAsync(HttpClient client, HttpMethod method, string url, object body)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request, CancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task SetUsersAsync(HttpClient client, JsonObject role, params Guid[] userIds)
    {
        using var response = await client.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds, version = role["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        role["version"] = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();
    }

    private static async Task<JsonObject> UpdateRoleAsync(HttpClient client, JsonObject role, string[] permissions)
    {
        using var response = await client.PutAsJsonAsync(
            $"{Roles}/{role["id"]}",
            new { name = role["name"]!.GetValue<string>(), defaultScope = role["defaultScope"]!.GetValue<string>(), permissions, dataScopes = role["dataScopes"], fieldRules = role["fieldRules"], version = role["version"] },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }
}
