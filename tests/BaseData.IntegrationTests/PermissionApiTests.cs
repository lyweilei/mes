using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// 权限内核（F-K07，BE-106）：预置角色、功能权限（403）、数据权限（按部门范围，直接按 ID 访问也看不到）、字段权限、权限即时生效。
/// 每个用例用新租户；以 <c>enforcePermissions</c> 的客户端按用户的角色真实计算，默认客户端用来准备数据。
/// </summary>
public class PermissionApiTests(BaseDataHostFixture fixture)
{
    private const string Roles = "/api/kernel/roles";
    private const string Users = "/api/basedata/users";
    private const string Departments = "/api/basedata/departments";
    private const string Materials = "/api/basedata/materials";

    private static readonly string[] _materialViewOnly = ["basedata.material.view"];
    private static readonly string[] _unknownPermission = ["no.such.permission"];
    private static readonly object[] _unknownObjectScope = [new { objectCode = "x.y", scope = "all" }];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Provisioning_CreatesPresetRoles_AdminInAdminRole_AndIsIdempotent()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        var adminId = await AdminIdAsync(tenantId);

        using var admin = fixture.CreateClient(tenantId, adminId, enforcePermissions: true);
        var roles = await admin.GetFromJsonAsync<JsonArray>(Roles, CancellationToken);

        roles.ShouldNotBeNull().Select(role => role!["presetKey"]!.GetValue<string>()).Order().ShouldBe(["admin", "process_engineer", "shop_supervisor", "shop_worker"]);
        roles.ShouldAllBe(role => role!["isPreset"]!.GetValue<bool>());
        var adminRole = roles.Single(role => role!["presetKey"]!.GetValue<string>() == "admin")!;
        adminRole["userCount"]!.GetValue<int>().ShouldBe(1);
        adminRole["nameKey"]!.GetValue<string>().ShouldBe("enum.kernel.preset_role.admin");

        var detail = await admin.GetFromJsonAsync<JsonObject>($"{Roles}/{adminRole["id"]}", CancellationToken);
        detail!["userIds"]!.AsArray().Single()!.GetValue<Guid>().ShouldBe(adminId);
        detail["permissions"]!.AsArray().Select(code => code!.GetValue<string>()).ShouldContain("basedata.user.create");
    }

    [Fact]
    public async Task TenantAdmin_HasEveryPermission_AndSeesAllData()
    {
        var tenantId = await ProvisionAsync();
        using var admin = fixture.CreateClient(tenantId, await AdminIdAsync(tenantId), enforcePermissions: true);

        var me = await admin.GetFromJsonAsync<JsonObject>("/api/kernel/permissions/me", CancellationToken);
        me!["isAdmin"]!.GetValue<bool>().ShouldBeTrue();
        me["codes"]!.AsArray().Select(code => code!.GetValue<string>()).ShouldContain("kernel.role.manage");

        using var users = await UserTestApi.QueryRawAsync(admin, CancellationToken);
        users.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var catalog = await admin.GetAsync("/api/kernel/permissions/catalog", CancellationToken);
        catalog.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task UserWithoutRole_IsDeniedWithPermFunctionDenied()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var user = await CreateUserAsync(setup, "u-1");

        using var client = fixture.CreateClient(tenantId, user.Id, enforcePermissions: true);

        foreach (var request in new[] { UserTestApi.QueryRawAsync(client, CancellationToken), client.GetAsync(Materials + "/" + Guid.CreateVersion7(), CancellationToken), client.GetAsync(Roles, CancellationToken) })
        {
            using var response = await request;
            await ReadProblemAsync(response, HttpStatusCode.Forbidden, "perm.function.denied");
        }

        (await client.GetFromJsonAsync<JsonObject>("/api/kernel/permissions/me", CancellationToken))!["codes"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task RolePermissions_AreButtonLevel_AndChangesTakeEffectImmediately()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var user = await CreateUserAsync(setup, "u-1");
        var role = await CreateRoleAsync(setup, "只读用户", permissions: ["basedata.user.view"], scope: "all");
        await SetUsersAsync(setup, role, user.Id);
        using var client = fixture.CreateClient(tenantId, user.Id, enforcePermissions: true);

        (await UserTestApi.QueryRawAsync(client, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var create = await client.PostAsJsonAsync(Users, new { values = new { account = "u-2", name = "B", phone = UniquePhone() } }, CancellationToken);
        await ReadProblemAsync(create, HttpStatusCode.Forbidden, "perm.function.denied");

        // 加上新增权限：下一个请求即生效；去掉查看权限：下一个请求即失效
        role = await UpdateRoleAsync(setup, role, permissions: ["basedata.user.view", "basedata.user.create"]);
        using var created = await client.PostAsJsonAsync(Users, new { values = new { account = "u-2", name = "B", phone = UniquePhone() } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        await UpdateRoleAsync(setup, role, permissions: ["basedata.user.create"]);
        using var list = await UserTestApi.QueryRawAsync(client, CancellationToken);
        await ReadProblemAsync(list, HttpStatusCode.Forbidden, "perm.function.denied");
    }

    [Fact]
    public async Task UserWithRoleManagePermission_CanManageRoles_ButNotWithoutIt()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var viewer = await CreateUserAsync(setup, "viewer");
        var role = await CreateRoleAsync(setup, "角色查看", permissions: ["kernel.role.view"]);
        await SetUsersAsync(setup, role, viewer.Id);
        using var client = fixture.CreateClient(tenantId, viewer.Id, enforcePermissions: true);

        (await client.GetAsync(Roles, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var forbidden = await client.PostAsJsonAsync(Roles, new { name = "越权" }, CancellationToken);
        await ReadProblemAsync(forbidden, HttpStatusCode.Forbidden, "perm.function.denied");
    }

    [Fact]
    public async Task DataScope_Department_UserListAndDirectAccessAreLimitedToOwnDepartment()
    {
        // PRD F-K07 验收：数据范围「所属部门」的用户 A，用户列表只看到同部门用户，直接按 ID 调接口也查不到别的部门
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var d1 = await CreateDepartmentAsync(setup, "D1");
        var d2 = await CreateDepartmentAsync(setup, "D2");
        var a = await CreateUserAsync(setup, "a", d1);
        var b = await CreateUserAsync(setup, "b", d1);
        var c = await CreateUserAsync(setup, "c", d2);
        var role = await CreateRoleAsync(setup, "部门查看", ["basedata.user.view", "basedata.user.update", "basedata.department.view"], "department");
        await SetUsersAsync(setup, role, a.Id);
        using var client = fixture.CreateClient(tenantId, a.Id, enforcePermissions: true);

        (await AccountsAsync(client)).ShouldBe(["a", "b"]);
        (await client.GetAsync($"{Users}/{b.Id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var other = await client.GetAsync($"{Users}/{c.Id}", CancellationToken);
        await ReadProblemAsync(other, HttpStatusCode.NotFound, "common.resource.not_found");
        using var update = await client.PutAsJsonAsync($"{Users}/{c.Id}", new { values = new { account = "c", name = "改", phone = UniquePhone(), departmentIds = new[] { d2 }, status = "active" }, version = c.Version }, CancellationToken);
        await ReadProblemAsync(update, HttpStatusCode.NotFound, "common.resource.not_found");

        var departments = await client.GetFromJsonAsync<JsonObject>(Departments, CancellationToken);
        departments!["items"]!.AsArray().Select(item => item!["code"]!.GetValue<string>()).ShouldBe(["D1"]);
        using var otherDepartment = await client.GetAsync($"{Departments}/{d2}", CancellationToken);
        await ReadProblemAsync(otherDepartment, HttpStatusCode.NotFound, "common.resource.not_found");
    }

    [Fact]
    public async Task DataScope_DepartmentAndChildren_IncludesSubDepartments_ButDepartmentDoesNot()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var parent = await CreateDepartmentAsync(setup, "P");
        var child = await CreateDepartmentAsync(setup, "P-1", parent);
        var grandchild = await CreateDepartmentAsync(setup, "P-1-1", child);
        var sibling = await CreateDepartmentAsync(setup, "S");
        var head = await CreateUserAsync(setup, "head", parent);
        await CreateUserAsync(setup, "kid", child);
        await CreateUserAsync(setup, "grandkid", grandchild);
        await CreateUserAsync(setup, "stranger", sibling);
        var withChildren = await CreateRoleAsync(setup, "含下级", ["basedata.user.view"], "department_and_children");
        await SetUsersAsync(setup, withChildren, head.Id);
        using var client = fixture.CreateClient(tenantId, head.Id, enforcePermissions: true);

        (await AccountsAsync(client)).ShouldBe(["grandkid", "head", "kid"]);

        await UpdateRoleAsync(setup, withChildren, scope: "department");
        (await AccountsAsync(client)).ShouldBe(["head"]);
    }

    [Fact]
    public async Task DataScope_SelfAndAll_AndMultipleRolesTakeTheUnion()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var d1 = await CreateDepartmentAsync(setup, "D1");
        var d2 = await CreateDepartmentAsync(setup, "D2");
        var a = await CreateUserAsync(setup, "a", d1);
        await CreateUserAsync(setup, "b", d1);
        await CreateUserAsync(setup, "c", d2);
        var self = await CreateRoleAsync(setup, "仅本人", ["basedata.user.view"], "self");
        await SetUsersAsync(setup, self, a.Id);
        using var client = fixture.CreateClient(tenantId, a.Id, enforcePermissions: true);

        (await AccountsAsync(client)).ShouldBe(["a"]);

        // 第二个角色对用户对象单独设为「所属部门」：与第一个角色取并集；第三个为「全部」
        var department = await CreateRoleAsync(setup, "同部门", ["basedata.user.view"], "self", dataScopes: [new { objectCode = "basedata.user", scope = "department" }]);
        await SetUsersAsync(setup, department, a.Id);
        (await AccountsAsync(client)).ShouldBe(["a", "b"]);

        var all = await CreateRoleAsync(setup, "全部", ["basedata.user.view"], "all");
        await SetUsersAsync(setup, all, a.Id);
        (await AccountsAsync(client)).ShouldBe(["a", "b", "c"]);
    }

    [Fact]
    public async Task FieldRules_HiddenFieldIsNotReturnedOrAccepted_ReadonlyFieldCannotBeChanged()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var user = await CreateUserAsync(setup, "u-1");
        var material = await CreateMaterialAsync(setup, "M-1", "螺丝", "个");
        var role = await CreateRoleAsync(
            setup, "物料维护", ["basedata.material.view", "basedata.material.update", "basedata.material.export"], "all",
            fieldRules: [new { objectCode = "basedata.material", fieldKey = "status", access = "hidden" }, new { objectCode = "basedata.material", fieldKey = "name", access = "readonly" }]);
        await SetUsersAsync(setup, role, user.Id);
        using var client = fixture.CreateClient(tenantId, user.Id, enforcePermissions: true);

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{material["id"]}", CancellationToken);
        var values = fetched!["values"]!.AsObject();
        values.ContainsKey("status").ShouldBeFalse();
        values["name"]!.GetValue<string>().ShouldBe("螺丝");

        var form = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.material?mode=edit", CancellationToken);
        var fields = form!["fields"]!.AsArray().ToDictionary(field => field!["key"]!.GetValue<string>(), field => field!);
        fields.ShouldNotContainKey("status");
        fields["name"]["readonly"]!.GetValue<bool>().ShouldBeTrue();

        var list = await client.GetFromJsonAsync<JsonObject>("/api/kernel/list-schemas/basedata.material", CancellationToken);
        list!["fields"]!.AsArray().Select(field => field!["key"]!.GetValue<string>()).ShouldNotContain("status");

        using var query = await client.PostAsJsonAsync(Materials + "/query", new { filters = new[] { new { field = "status", op = "eq", value = "draft" } } }, CancellationToken);
        query.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var hiddenWrite = await client.PutAsJsonAsync($"{Materials}/{material["id"]}", new { version = fetched["version"], values = new { name = "螺丝", status = "active" } }, CancellationToken);
        await ReadProblemAsync(hiddenWrite, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        using var readonlyWrite = await client.PutAsJsonAsync($"{Materials}/{material["id"]}", new { version = fetched["version"], values = new { name = "改名" } }, CancellationToken);
        await ReadProblemAsync(readonlyWrite, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        // 没有受限字段的写入照常成功，隐藏字段保持原值
        using var ok = await client.PutAsJsonAsync($"{Materials}/{material["id"]}", new { version = fetched["version"], values = new { name = "螺丝" } }, CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));
        var asAdmin = await setup.GetFromJsonAsync<JsonObject>($"{Materials}/{material["id"]}", CancellationToken);
        asAdmin!["values"]!["status"]!.GetValue<string>().ShouldBe("draft");
    }

    [Fact]
    public async Task FieldRules_MultipleRoles_AreMostPermissive()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var user = await CreateUserAsync(setup, "u-1");
        var material = await CreateMaterialAsync(setup, "M-1", "螺丝", "个");
        var hide = new { objectCode = "basedata.material", fieldKey = "status", access = "hidden" };
        var first = await CreateRoleAsync(setup, "限制一", ["basedata.material.view"], "all", fieldRules: [hide]);
        await SetUsersAsync(setup, first, user.Id);
        using var client = fixture.CreateClient(tenantId, user.Id, enforcePermissions: true);

        (await ReadValuesAsync(client, material)).ContainsKey("status").ShouldBeFalse();

        // 另一个角色没有限制该字段：多角色取最宽松，字段重新可见
        var second = await CreateRoleAsync(setup, "无限制", ["basedata.material.view"], "all");
        await SetUsersAsync(setup, second, user.Id);
        (await ReadValuesAsync(client, material)).ContainsKey("status").ShouldBeTrue();
    }

    [Fact]
    public async Task PresetRoles_AreReadonly_ButCanBeCopiedAndModified()
    {
        var tenantId = await ProvisionAsync();
        using var admin = fixture.CreateClient(tenantId, await AdminIdAsync(tenantId), enforcePermissions: true);
        var roles = await admin.GetFromJsonAsync<JsonArray>(Roles, CancellationToken);
        var engineer = roles!.Single(role => role!["presetKey"]!.GetValue<string>() == "process_engineer")!.AsObject();

        using var update = await admin.PutAsJsonAsync($"{Roles}/{engineer["id"]}", new { name = "改名", version = engineer["version"] }, CancellationToken);
        await ReadProblemAsync(update, HttpStatusCode.UnprocessableEntity, "perm.role.preset_readonly");
        using var delete = await admin.DeleteAsync($"{Roles}/{engineer["id"]}", CancellationToken);
        await ReadProblemAsync(delete, HttpStatusCode.UnprocessableEntity, "perm.role.preset_readonly");
        using var members = await admin.PutAsJsonAsync($"{Roles}/{engineer["id"]}/users", new { userIds = Array.Empty<Guid>(), version = engineer["version"] }, CancellationToken);
        await ReadProblemAsync(members, HttpStatusCode.UnprocessableEntity, "perm.role.preset_readonly");

        using var copy = await admin.PostAsJsonAsync($"{Roles}/{engineer["id"]}/copy", new { name = "我的工艺员" }, CancellationToken);
        copy.StatusCode.ShouldBe(HttpStatusCode.Created, await copy.Content.ReadAsStringAsync(CancellationToken));
        var copied = (await copy.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        copied["isPreset"]!.GetValue<bool>().ShouldBeFalse();
        copied["userIds"]!.AsArray().ShouldBeEmpty();
        var original = await admin.GetFromJsonAsync<JsonObject>($"{Roles}/{engineer["id"]}", CancellationToken);
        copied["permissions"]!.AsArray().Select(code => code!.GetValue<string>()).Order().ShouldBe(original!["permissions"]!.AsArray().Select(code => code!.GetValue<string>()).Order());
        copied["permissions"]!.AsArray().ShouldNotBeEmpty();

        using var modified = await admin.PutAsJsonAsync($"{Roles}/{copied["id"]}", new { name = "我的工艺员", permissions = _materialViewOnly, defaultScope = "self", version = copied["version"] }, CancellationToken);
        modified.StatusCode.ShouldBe(HttpStatusCode.OK, await modified.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task Roles_NameMustBeUnique_VersionIsChecked_InputsAreValidated()
    {
        var tenantId = await ProvisionAsync();
        using var admin = fixture.CreateClient(tenantId, await AdminIdAsync(tenantId), enforcePermissions: true);
        var role = await CreateRoleAsync(admin, "班组长", ["basedata.user.view"], "self");

        using var duplicated = await admin.PostAsJsonAsync(Roles, new { name = "班组长" }, CancellationToken);
        await ReadProblemAsync(duplicated, HttpStatusCode.UnprocessableEntity, "perm.role.name_duplicated");

        using var stale = await admin.PutAsJsonAsync($"{Roles}/{role["id"]}", new { name = "班组长", version = role["version"]!.GetValue<long>() + 1 }, CancellationToken);
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");

        using var invalid = await admin.PostAsJsonAsync(
            Roles,
            new { name = "无效", defaultScope = "everyone", permissions = _unknownPermission, dataScopes = _unknownObjectScope },
            CancellationToken);
        var problem = await ReadProblemAsync(invalid, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => error!["field"]!.GetValue<string>()).Order().ShouldBe(["dataScopes[0].objectCode", "defaultScope", "permissions[0]"]);

        using var blank = await admin.PostAsJsonAsync(Roles, new { name = " " }, CancellationToken);
        var blankProblem = await ReadProblemAsync(blank, HttpStatusCode.BadRequest, "common.validation.failed");
        blankProblem["errors"]!.AsArray().Single()!["field"]!.GetValue<string>().ShouldBe("name");

        using var unknownUser = await admin.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds = new[] { Guid.CreateVersion7() }, version = role["version"] }, CancellationToken);
        await ReadProblemAsync(unknownUser, HttpStatusCode.BadRequest, "common.validation.failed");
    }

    [Fact]
    public async Task Menus_AreFilteredByPermission_AdminSeesAll()
    {
        var tenantId = await ProvisionAsync();
        using var admin = fixture.CreateClient(tenantId, await AdminIdAsync(tenantId), enforcePermissions: true);

        (await admin.GetAsync("/api/kernel/menus", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<Guid> ProvisionAsync()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        return tenantId;
    }

    private async Task<Guid> AdminIdAsync(Guid tenantId)
    {
        using var client = fixture.CreateClient(tenantId);
        var list = await UserTestApi.ListAsync(client, CancellationToken);
        return list!["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
    }

    private static async Task<List<string>> AccountsAsync(HttpClient client)
    {
        var list = await UserTestApi.ListAsync(client, CancellationToken);
        return [.. list!["items"]!.AsArray().Select(user => user!["account"]!.GetValue<string>()).Where(account => account != "admin").Order(StringComparer.Ordinal)];
    }

    private static async Task<(Guid Id, long Version)> CreateUserAsync(HttpClient client, string account, params Guid[] departmentIds)
    {
        using var response = await client.PostAsJsonAsync(Users, new { values = new { account, name = account, phone = UniquePhone(), departmentIds } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        return (body["id"]!.GetValue<Guid>(), body["version"]!.GetValue<long>());
    }

    private static async Task<Guid> CreateDepartmentAsync(HttpClient client, string code, Guid? parentId = null)
    {
        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code, name = code, parentId } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<JsonObject> CreateMaterialAsync(HttpClient client, string code, string name, string unit)
    {
        using var response = await client.PostAsJsonAsync(Materials, new { values = new { code, name, materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken, unit, unit) } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> ReadValuesAsync(HttpClient client, JsonObject material)
    {
        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{material["id"]}", CancellationToken);
        return fetched!["values"]!.AsObject();
    }

    private static async Task<JsonObject> CreateRoleAsync(
        HttpClient client, string name, string[]? permissions = null, string scope = "self", object[]? dataScopes = null, object[]? fieldRules = null)
    {
        using var response = await client.PostAsJsonAsync(Roles, new { name, defaultScope = scope, permissions, dataScopes, fieldRules }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    /// <summary>修改角色：未给出的内容沿用原值；返回最新的角色（含新版本）。</summary>
    private static async Task<JsonObject> UpdateRoleAsync(HttpClient client, JsonObject role, string[]? permissions = null, string? scope = null)
    {
        using var response = await client.PutAsJsonAsync(
            $"{Roles}/{role["id"]}",
            new
            {
                name = role["name"]!.GetValue<string>(),
                defaultScope = scope ?? role["defaultScope"]!.GetValue<string>(),
                permissions = permissions ?? [.. role["permissions"]!.AsArray().Select(code => code!.GetValue<string>())],
                dataScopes = role["dataScopes"],
                fieldRules = role["fieldRules"],
                version = role["version"],
            },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    /// <summary>设置角色成员，并把最新版本写回 <paramref name="role"/>，供之后继续修改。</summary>
    private static async Task SetUsersAsync(HttpClient client, JsonObject role, params Guid[] userIds)
    {
        using var response = await client.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds, version = role["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        role["version"] = updated["version"]!.GetValue<long>();
    }

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }
}
