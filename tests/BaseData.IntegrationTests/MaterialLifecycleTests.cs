using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// 物料状态机（草稿 → 启用 ↔ 停用，ADR 0092）与默认工艺路线（PRD F-B03：自制件可选，引用 F-B05）。
/// 状态只经启用 / 停用动作变更；默认工艺路线只有自制件可设、新选用须为已生效的路线，字段权限可把它设为只读。
/// </summary>
public class MaterialLifecycleTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Routings = "/api/basedata/routings";
    private const string Processes = "/api/basedata/processes";
    private const string Roles = "/api/kernel/roles";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_AlwaysStartsAsDraft_AndStatusCannotBeSetDirectly()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);

        // 回显缺省值 draft 可以，其他值被拒（状态是只读字段，只经状态机动作变更）
        var ok = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-1", name = "a", materialType = "self_made", uomId = uom, status = "draft" } }, HttpStatusCode.Created);
        ok["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        using var forged = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-2", name = "b", materialType = "self_made", uomId = uom, status = "active" } }, CancellationToken);
        await ProblemAsync(forged, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        using var edit = await client.PutAsJsonAsync($"{Materials}/{ok["id"]}", new { version = ok["version"], values = new { status = "active" } }, CancellationToken);
        await ProblemAsync(edit, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
    }

    [Fact]
    public async Task EnableAndDisable_FollowTheStateMachine_AndAreRecordedInTheAuditLog()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var id = await MaterialTestData.CreateAsync(client, "M-1", "支架", "purchased", uom, CancellationToken, status: "draft");

        // 草稿只能启用；启用只能停用；停用可再次启用
        (await ActionsAsync(client, $"{Materials}/{id}/actions")).ShouldBe(["enable"]);
        (await ActionsAsync(client, $"{Materials}/actions?status=active")).ShouldBe(["disable"]);
        (await ActionsAsync(client, $"{Materials}/actions?status=disabled")).ShouldBe(["enable"]);
        (await ActionsAsync(client, $"{Materials}/actions?status=nope")).ShouldBeEmpty();

        using var tooEarly = await client.PostAsJsonAsync($"{Materials}/{id}/disable", new { version = (await GetAsync(client, id))["version"]!.GetValue<long>() }, CancellationToken);
        await ProblemAsync(tooEarly, HttpStatusCode.UnprocessableEntity, "kernel.workflow.action_not_allowed");

        var enabled = await MaterialTestData.FireAsync(client, id, "enable", CancellationToken);
        enabled["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        (await ActionsAsync(client, $"{Materials}/{id}/actions")).ShouldBe(["disable"]);

        using var twice = await client.PostAsJsonAsync($"{Materials}/{id}/enable", new { version = enabled["version"]!.GetValue<long>() }, CancellationToken);
        await ProblemAsync(twice, HttpStatusCode.UnprocessableEntity, "kernel.workflow.action_not_allowed");

        var disabled = await MaterialTestData.FireAsync(client, id, "disable", CancellationToken);
        disabled["values"]!["status"]!.GetValue<string>().ShouldBe("disabled");
        (await MaterialTestData.FireAsync(client, id, "enable", CancellationToken))["values"]!["status"]!.GetValue<string>().ShouldBe("active");

        // 过期的 version 得到并发冲突
        using var stale = await client.PostAsJsonAsync($"{Materials}/{id}/disable", new { version = enabled["version"]!.GetValue<long>() }, CancellationToken);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict, await stale.Content.ReadAsStringAsync(CancellationToken));

        var history = await client.GetFromJsonAsync<JsonObject>($"/api/kernel/audit-logs/records/basedata.material/{id}", CancellationToken);
        var statusChanges = history!["items"]!.AsArray()
            .SelectMany(item => item!["changes"]!.AsArray())
            .Where(change => change!["field"]!.GetValue<string>() == "status")
            .Select(change => $"{change!["old"]}>{change["new"]}")
            .Reverse()
            .ToList();
        statusChanges.ShouldBe([">draft", "draft>active", "active>disabled", "disabled>active"]); // 首条是创建时置为草稿
    }

    [Fact]
    public async Task EnableAndDisable_RequireTheMaterialUpdatePermission_AndOtherTenantsGetNotFound()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var uom = await MaterialTestData.UnitAsync(setup, CancellationToken);
        var id = await MaterialTestData.CreateAsync(setup, "M-1", "支架", "purchased", uom, CancellationToken, status: "draft");
        var version = (await GetAsync(setup, id))["version"]!.GetValue<long>();

        var viewer = await UserWithRoleAsync(tenantId, setup, "只读", ["basedata.material.view"]);
        using (var denied = await viewer.PostAsJsonAsync($"{Materials}/{id}/enable", new { version }, CancellationToken))
        {
            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        var maintainer = await UserWithRoleAsync(tenantId, setup, "维护", ["basedata.material.view", "basedata.material.update"]);
        using (var allowed = await maintainer.PostAsJsonAsync($"{Materials}/{id}/enable", new { version }, CancellationToken))
        {
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK, await allowed.Content.ReadAsStringAsync(CancellationToken));
        }

        using var otherTenant = fixture.CreateClient(await ProvisionAsync());
        using var foreign = await otherTenant.PostAsJsonAsync($"{Materials}/{id}/disable", new { version }, CancellationToken);
        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        viewer.Dispose();
        maintainer.Dispose();
    }

    [Fact]
    public async Task OnlyEnabledMaterials_AreOfferedAsCandidates_AndDisablingKeepsExistingReferences()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var draft = await MaterialTestData.CreateAsync(client, "M-D", "草稿件", "purchased", uom, CancellationToken, status: "draft");
        var active = await MaterialTestData.CreateAsync(client, "M-A", "启用件", "purchased", uom, CancellationToken);
        var disabled = await MaterialTestData.CreateAsync(client, "M-S", "停用件", "purchased", uom, CancellationToken, status: "disabled");

        var lookup = await client.GetFromJsonAsync<JsonObject>($"{Materials}/lookup", CancellationToken);
        var ids = lookup!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>()).ToList();
        ids.ShouldContain(active);
        ids.ShouldNotContain(draft);
        ids.ShouldNotContain(disabled);

        // 停用后物料仍可读取，已有记录不受影响；重新启用后又进入候选项
        (await GetAsync(client, disabled))["values"]!["status"]!.GetValue<string>().ShouldBe("disabled");
        await MaterialTestData.FireAsync(client, disabled, "enable", CancellationToken);
        var again = await client.GetFromJsonAsync<JsonObject>($"{Materials}/lookup", CancellationToken);
        again!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>()).ShouldContain(disabled);
    }

    [Fact]
    public async Task DefaultRouting_IsOnlyForSelfMadeMaterials_AndMustBeAnActiveRoutingWhenSelected()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var process = await ProcessAsync(client, "OP-10", "车削");
        var draftRouting = await RoutingAsync(client, "RT-D", process, activate: false);
        var activeRouting = await RoutingAsync(client, "RT-A", process, activate: true);

        // 候选项只含已生效的路线
        var lookup = await client.GetFromJsonAsync<JsonObject>($"{Routings}/lookup", CancellationToken);
        var candidates = lookup!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>()).ToList();
        candidates.ShouldBe([activeRouting]);

        // 外购件 / 委外件 / 虚拟件不能设默认工艺路线
        foreach (var type in new[] { "purchased", "outsourced", "phantom" })
        {
            using var response = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-" + type, name = type, materialType = type, uomId = uom, defaultRoutingId = activeRouting } }, CancellationToken);
            await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "basedata.material.default_routing_not_allowed");
        }

        // 未生效的路线、不存在的路线不能选
        using var notActive = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-1", name = "a", materialType = "self_made", uomId = uom, defaultRoutingId = draftRouting } }, CancellationToken);
        await ProblemAsync(notActive, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
        using var missing = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-2", name = "a", materialType = "self_made", uomId = uom, defaultRoutingId = Guid.CreateVersion7() } }, CancellationToken);
        await ProblemAsync(missing, HttpStatusCode.BadRequest, "common.validation.failed");

        // 自制件可设，详情带出路线显示名
        var created = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-3", name = "成品", materialType = "self_made", uomId = uom, defaultRoutingId = activeRouting } }, HttpStatusCode.Created);
        created["values"]!["defaultRoutingId"]!.GetValue<Guid>().ShouldBe(activeRouting);
        created["display"]!["defaultRoutingId"]!.GetValue<string>().ShouldBe("RT-A 路线-RT-A");

        // 改成外购件时必须同时清掉默认工艺路线
        using var retype = await client.PutAsJsonAsync($"{Materials}/{created["id"]}", new { version = created["version"], values = new { materialType = "purchased" } }, CancellationToken);
        await ProblemAsync(retype, HttpStatusCode.UnprocessableEntity, "basedata.material.default_routing_not_allowed");
        var cleared = await SaveAsync(client, HttpMethod.Put, $"{Materials}/{created["id"]}", new { version = created["version"], values = new { materialType = "purchased", defaultRoutingId = (Guid?)null } }, HttpStatusCode.OK);
        cleared["values"]!["defaultRoutingId"].ShouldBeNull();
    }

    [Fact]
    public async Task DefaultRouting_KeepsWorkingAfterTheRoutingIsDeactivated_AndTheRoutingCannotBeDeleted()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var process = await ProcessAsync(client, "OP-10", "车削");
        var routing = await RoutingAsync(client, "RT-A", process, activate: true);
        var material = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-1", name = "成品", materialType = "self_made", uomId = uom, defaultRoutingId = routing } }, HttpStatusCode.Created);

        using var deactivate = await client.PostAsJsonAsync($"{Routings}/{routing}/deactivate", new { }, CancellationToken);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));

        // 已有引用不受影响：显示名照常，修改其他字段照常成功；但不能再把它选给别的物料
        var renamed = await SaveAsync(client, HttpMethod.Put, $"{Materials}/{material["id"]}", new { version = material["version"], values = new { name = "成品（改）" } }, HttpStatusCode.OK);
        renamed["values"]!["defaultRoutingId"]!.GetValue<Guid>().ShouldBe(routing);
        renamed["display"]!["defaultRoutingId"]!.GetValue<string>().ShouldBe("RT-A 路线-RT-A");
        using var other = await client.PostAsJsonAsync(Materials, new { values = new { code = "M-2", name = "b", materialType = "self_made", uomId = uom, defaultRoutingId = routing } }, CancellationToken);
        await ProblemAsync(other, HttpStatusCode.UnprocessableEntity, "common.record.disabled");

        // 被物料作默认路线的路线不能被物理删除（失效的路线本来也不是草稿，删除被拒）
        using var delete = await client.DeleteAsync($"{Routings}/{routing}", CancellationToken);
        delete.IsSuccessStatusCode.ShouldBeFalse();
    }

    [Fact]
    public async Task DefaultRouting_FieldPermission_CanMakeItReadonlyOrHiddenForARole()
    {
        var tenantId = await ProvisionAsync();
        using var setup = fixture.CreateClient(tenantId);
        var uom = await MaterialTestData.UnitAsync(setup, CancellationToken);
        var process = await ProcessAsync(setup, "OP-10", "车削");
        var routing = await RoutingAsync(setup, "RT-A", process, activate: true);
        var other = await RoutingAsync(setup, "RT-B", process, activate: true);
        var material = await SaveAsync(setup, HttpMethod.Post, Materials, new { values = new { code = "M-1", name = "成品", materialType = "self_made", uomId = uom, defaultRoutingId = routing } }, HttpStatusCode.Created);

        // 矩阵示例：某角色对物料「默认工艺路线」只读
        var user = await UserAsync(setup, "u-1");
        var role = await RoleAsync(
            setup, "物料维护", ["basedata.material.view", "basedata.material.update"],
            [new { objectCode = "basedata.material", fieldKey = "defaultRoutingId", access = "readonly" }]);
        await SetUsersAsync(setup, role, user);
        using var client = fixture.CreateClient(tenantId, user, enforcePermissions: true);

        var form = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.material?mode=edit", CancellationToken);
        var field = form!["fields"]!.AsArray().Single(item => item!["key"]!.GetValue<string>() == "defaultRoutingId")!;
        field["readonly"]!.GetValue<bool>().ShouldBeTrue();

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{material["id"]}", CancellationToken);
        fetched!["values"]!["defaultRoutingId"]!.GetValue<Guid>().ShouldBe(routing);

        using var change = await client.PutAsJsonAsync($"{Materials}/{material["id"]}", new { version = fetched["version"], values = new { defaultRoutingId = other } }, CancellationToken);
        await ProblemAsync(change, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        // 不改默认工艺路线的修改照常成功，值保持不变
        using var ok = await client.PutAsJsonAsync($"{Materials}/{material["id"]}", new { version = fetched["version"], values = new { name = "成品（改）" } }, CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));
        var admin = await GetAsync(setup, material["id"]!.GetValue<Guid>());
        admin["values"]!["defaultRoutingId"]!.GetValue<Guid>().ShouldBe(routing);
    }

    private static async Task<JsonObject> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", CancellationToken))!;

    private static async Task<List<string>> ActionsAsync(HttpClient client, string url)
    {
        var actions = await client.GetFromJsonAsync<JsonArray>(url, CancellationToken);
        return [.. actions!.Select(action => action!["action"]!.GetValue<string>())];
    }

    private static async Task<JsonObject> SaveAsync(HttpClient client, HttpMethod method, string url, object body, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<Guid> ProcessAsync(HttpClient client, string code, string name)
    {
        var created = await SaveAsync(client, HttpMethod.Post, Processes, new { values = new { code, name, processingType = "self_made" } }, HttpStatusCode.Created);
        return created["id"]!.GetValue<Guid>();
    }

    /// <summary>新建一条只含一道工序的工艺路线；<paramref name="activate"/> 为真时提交使其生效（测试租户没有审批流）。</summary>
    private static async Task<Guid> RoutingAsync(HttpClient client, string code, Guid process, bool activate)
    {
        var created = await SaveAsync(
            client, HttpMethod.Post, Routings,
            new { values = new { code, name = "路线-" + code, steps = new[] { new { processId = process, unitHours = "1", standardBatch = "1" } } } },
            HttpStatusCode.Created);
        var id = created["id"]!.GetValue<Guid>();
        if (activate)
        {
            using var submit = await client.PostAsJsonAsync($"{Routings}/{id}/submit", new { }, CancellationToken);
            submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync(CancellationToken));
        }

        return id;
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<Guid> ProvisionAsync()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        return tenantId;
    }

    private static async Task<Guid> UserAsync(HttpClient client, string account)
    {
        var created = await SaveAsync(client, HttpMethod.Post, "/api/basedata/users", new { values = new { account, name = account, phone = UniquePhone() } }, HttpStatusCode.Created);
        return created["id"]!.GetValue<Guid>();
    }

    private static async Task<JsonObject> RoleAsync(HttpClient client, string name, string[] permissions, object[]? fieldRules = null) =>
        await SaveAsync(client, HttpMethod.Post, Roles, new { name, defaultScope = "all", permissions, fieldRules }, HttpStatusCode.Created);

    private static async Task SetUsersAsync(HttpClient client, JsonObject role, params Guid[] userIds)
    {
        using var response = await client.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds, version = role["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    /// <summary>新建用户并授予只含 <paramref name="permissions"/> 的角色，返回按该用户真实计算权限的客户端。</summary>
    private async Task<HttpClient> UserWithRoleAsync(Guid tenantId, HttpClient setup, string roleName, string[] permissions)
    {
        var user = await UserAsync(setup, "u-" + Guid.CreateVersion7().ToString("N")[^8..]);
        var role = await RoleAsync(setup, roleName, permissions);
        await SetUsersAsync(setup, role, user);
        return fixture.CreateClient(tenantId, user, enforcePermissions: true);
    }

    private static async Task ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }
}
