using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// M1 验收（QA-103）：把 PRD 第 8 节能力覆盖矩阵里属于 M1 的各行，用「物料」串成一条完整流程，在同一个按真实开通流程建好的租户里走通。
/// 每一步只用内核能力、只经 HTTP 接口，权限按真实角色计算。BOM / 工艺路线 / 审批 / 状态机 / 打印 / 导入 / 配置包等行属于 M2 之后，不在此验收。
/// 各能力的细节用例仍在各自的测试类里，这里验证它们能在物料上一起工作。
/// </summary>
public class M1AcceptanceTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";
    private const string Roles = "/api/kernel/roles";
    private const string Users = "/api/basedata/users";
    private const string Views = "/api/kernel/list-views/basedata.material";
    private const string Logs = "/api/kernel/audit-logs";

    private static readonly string[] _workerPermissions = ["basedata.material.view", "basedata.material.update", "basedata.material.create"];
    private static readonly string[] _userView = ["basedata.user.view"];
    private static readonly string[] _viewerPermissions = ["basedata.material.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MaterialFullFlow_RunsOnKernelCapabilities_AcrossTheM1MatrixRows()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, Phone(), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var adminId = await AdminIdAsync(setup);
        using var admin = fixture.CreateClient(tenantId, adminId, enforcePermissions: true);

        // 自定义字段（含筛选）：物料加「客户料号」并参与筛选；再加附件字段「图纸」。不改代码、不重启
        await PostAsync(admin, Fields, new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true });
        await PostAsync(admin, Fields, new { code = "drawing", type = "attachment", name = "图纸" });
        var listSchema = await admin.GetFromJsonAsync<JsonObject>("/api/kernel/list-schemas/basedata.material", CancellationToken);
        listSchema!["fields"]!.AsArray().Select(field => field!["key"]!.GetValue<string>()).ShouldContain("ext.customer_part_no");

        // 编码规则：按分类独立流水（分类编码 + 4 位）
        using (var rule = await admin.PutAsJsonAsync(
            "/api/kernel/numbering/objects/basedata.material/rule",
            new { mode = "auto", segments = new object[] { new { kind = "category", categoryKey = "category" }, new { kind = "serial", length = 4, reset = "never" } } },
            CancellationToken))
        {
            rule.StatusCode.ShouldBe(HttpStatusCode.OK, await rule.Content.ReadAsStringAsync(CancellationToken));
        }

        var bolt = await PostAsync(admin, "/api/basedata/material-categories", new { values = new { code = "BOLT", name = "螺栓" } });
        var plate = await PostAsync(admin, "/api/basedata/material-categories", new { values = new { code = "PLATE", name = "板材" } });
        var unit = await MaterialTestData.UnitAsync(admin, CancellationToken);

        // 附件：物料图纸（申请 → 直传 → 确认）
        var drawing = await UploadAsync(admin, "图纸.pdf", 2048);

        var first = await CreateMaterialAsync(admin, unit, bolt, "螺栓 M6", new { customer_part_no = "KH-001", drawing = new[] { drawing } });
        var second = await CreateMaterialAsync(admin, unit, bolt, "螺栓 M8", new { customer_part_no = "KH-002" });
        var third = await CreateMaterialAsync(admin, unit, plate, "钢板", new { customer_part_no = "KH-100" });
        first["values"]!["code"]!.GetValue<string>().ShouldBe("BOLT0001");
        second["values"]!["code"]!.GetValue<string>().ShouldBe("BOLT0002");
        third["values"]!["code"]!.GetValue<string>().ShouldBe("PLATE0001");

        // 自定义字段筛选 + 列表显示名：用「客户料号」筛选，只命中一条
        using (var query = await admin.PostAsJsonAsync(
            Materials + "/query",
            new { page = 1, pageSize = 20, filters = new[] { new { field = "ext.customer_part_no", @operator = "eq", value = "KH-002" } } },
            CancellationToken))
        {
            query.StatusCode.ShouldBe(HttpStatusCode.OK, await query.Content.ReadAsStringAsync(CancellationToken));
            var result = (await query.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
            result["items"]!.AsArray().Select(item => item!["values"]!["code"]!.GetValue<string>()).ShouldBe(["BOLT0002"]);
        }

        // 动态表单：表单 Schema 含预置 + 自定义字段，附件字段带对象代码，由 Schema 渲染而非手写
        var form = await admin.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.material?mode=edit", CancellationToken);
        var formKeys = form!["fields"]!.AsArray().Select(field => field!["key"]!.GetValue<string>()).ToList();
        formKeys.ShouldContain("ext.customer_part_no");
        formKeys.ShouldContain("ext.drawing");

        // 列表与视图：个人视图只有本人可见，公共视图全员可见
        var worker = await CreateUserAsync(admin, "worker");
        var viewer = await CreateUserAsync(admin, "viewer");
        var workerRole = await PostAsync(admin, Roles, new
        {
            name = "物料员",
            defaultScope = "all",
            permissions = _workerPermissions,
            fieldRules = new object[] { new { objectCode = "basedata.material", fieldKey = "name", access = "readonly" } },
        });
        await SetUsersAsync(admin, workerRole, worker);
        var viewerRole = await PostAsync(admin, Roles, new { name = "只读", defaultScope = "all", permissions = _viewerPermissions });
        await SetUsersAsync(admin, viewerRole, viewer);
        using var workerClient = fixture.CreateClient(tenantId, worker, enforcePermissions: true);
        using var viewerClient = fixture.CreateClient(tenantId, viewer, enforcePermissions: true);

        var view = new { columns = new[] { new { key = "code" }, new { key = "ext.customer_part_no" } }, sort = new[] { new { field = "code", direction = "desc" } } };
        await PostAsync(workerClient, Views, new { scope = "personal", name = "我的视图", view.columns, view.sort });
        await PostAsync(admin, Views, new { scope = "public", name = "全员视图", view.columns, view.sort });
        (await viewerClient.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Select(item => item!["name"]!.GetValue<string>()).ShouldBe(["全员视图"]);
        (await workerClient.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Select(item => item!["name"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["全员视图", "我的视图"]);
        using (var publish = await workerClient.PostAsJsonAsync(Views, new { scope = "public", name = "越权", view.columns }, CancellationToken))
        {
            publish.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        // 功能权限：只读角色的删除 / 新增被拒；物料员没有删除权限
        using (var denied = await viewerClient.PostAsJsonAsync(Materials, new { values = new { name = "x", materialType = "self_made", uomId = unit } }, CancellationToken))
        {
            await ShouldBeProblemAsync(denied, HttpStatusCode.Forbidden, "perm.function.denied");
        }

        using (var noDelete = await workerClient.DeleteAsync($"{Materials}/{third["id"]}", CancellationToken))
        {
            await ShouldBeProblemAsync(noDelete, HttpStatusCode.Forbidden, "perm.function.denied");
        }

        // 字段权限：物料员对「名称」只读，改名被接口层拒绝；改客户料号可以
        var firstId = first["id"]!.GetValue<Guid>();
        using (var rename = await workerClient.PutAsJsonAsync($"{Materials}/{firstId}", new { version = first["version"], values = new { name = "改名" } }, CancellationToken))
        {
            await ShouldBeProblemAsync(rename, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        }

        using var edit = await workerClient.PutAsJsonAsync($"{Materials}/{firstId}", new { version = first["version"], values = new { ext = new { customer_part_no = "KH-001B" } } }, CancellationToken);
        edit.StatusCode.ShouldBe(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync(CancellationToken));

        // 数据权限：数据范围「所属部门」的用户只看到本部门的用户
        var dept1 = (await PostAsync(admin, "/api/basedata/departments", new { code = "D1", name = "一车间", isEnabled = true }))["id"]!.GetValue<Guid>();
        var dept2 = (await PostAsync(admin, "/api/basedata/departments", new { code = "D2", name = "二车间", isEnabled = true }))["id"]!.GetValue<Guid>();
        var lead = await CreateUserAsync(admin, "lead", dept1);
        await CreateUserAsync(admin, "mate", dept1);
        await CreateUserAsync(admin, "other", dept2);
        var scoped = await PostAsync(admin, Roles, new { name = "部门可见", defaultScope = "department", permissions = _userView });
        await SetUsersAsync(admin, scoped, lead);
        using var leadClient = fixture.CreateClient(tenantId, lead, enforcePermissions: true);
        var visible = await leadClient.GetFromJsonAsync<JsonObject>(Users + "?pageSize=100", CancellationToken);
        visible!["items"]!.AsArray().Select(user => user!["account"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["lead", "mate"]);

        // 操作日志：物料字段变更前后值；权限变更日志
        var history = await admin.GetFromJsonAsync<JsonObject>($"{Logs}/records/basedata.material/{firstId}", CancellationToken);
        var update = history!["items"]!.AsArray().First(item => item!["action"]!.GetValue<string>() == "update")!;
        update["userId"]!.GetValue<Guid>().ShouldBe(worker);
        var change = update["changes"]!.AsArray().Single()!;
        change["field"]!.GetValue<string>().ShouldBe("ext.customer_part_no");
        change["old"]!.GetValue<string>().ShouldBe("KH-001");
        change["new"]!.GetValue<string>().ShouldBe("KH-001B");
        var permissionLogs = await admin.GetFromJsonAsync<JsonObject>($"{Logs}?category=permission&pageSize=50", CancellationToken);
        permissionLogs!["items"]!.AsArray().Count.ShouldBeGreaterThanOrEqualTo(3); // 三个角色的创建

        // 附件：图纸能下载，且只能用于已声明的对象
        var attachments = await admin.GetFromJsonAsync<JsonObject>($"{Materials}/{firstId}", CancellationToken);
        attachments!["display"]!["ext.drawing"]!.AsArray().Select(name => name!.GetValue<string>()).ShouldBe(["图纸.pdf"]);
        var download = await admin.GetFromJsonAsync<JsonObject>($"/api/kernel/attachments/{drawing}/download-url", CancellationToken);
        download!["url"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task OtherTenants_NeverSeeTheMaterialFlowData()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        using var a = fixture.CreateClient(tenantA);
        using var b = fixture.CreateClient(tenantB);
        await PostAsync(a, Fields, new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true });
        var unit = await MaterialTestData.UnitAsync(a, CancellationToken);
        var material = await CreateMaterialAsync(a, unit, null, "仅 A 租户", new { customer_part_no = "X" }, "M-A");

        using var read = await b.GetAsync($"{Materials}/{material["id"]}", CancellationToken);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await b.GetFromJsonAsync<JsonArray>(Fields, CancellationToken))!.Select(field => field!["key"]!.GetValue<string>()).ShouldNotContain("ext.customer_part_no");
    }

    private static string Phone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<Guid> AdminIdAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonObject>(Users + "?pageSize=100", CancellationToken);
        return list!["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, params Guid[] departmentIds) =>
        (await PostAsync(client, Users, new { account, name = account, phone = Phone(), departmentIds }))["id"]!.GetValue<Guid>();

    private static async Task<JsonObject> CreateMaterialAsync(HttpClient client, Guid unit, JsonObject? category, string name, object ext, string? code = null) =>
        await PostAsync(client, Materials, new { values = new { code, name, materialType = "self_made", uomId = unit, categoryId = category?["id"]!.GetValue<Guid>(), ext } });

    private static async Task<JsonObject> PostAsync(HttpClient client, string url, object body)
    {
        using var response = await client.PostAsJsonAsync(url, body, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, $"POST {url}: {await response.Content.ReadAsStringAsync(CancellationToken)}");
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task SetUsersAsync(HttpClient client, JsonObject role, params Guid[] userIds)
    {
        using var response = await client.PutAsJsonAsync($"{Roles}/{role["id"]}/users", new { userIds, version = role["version"] }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    /// <summary>申请 → 把对象放进内存存储（模拟浏览器直传）→ 确认，返回附件 ID。</summary>
    private async Task<Guid> UploadAsync(HttpClient client, string fileName, long size)
    {
        using var request = await client.PostAsJsonAsync("/api/kernel/attachments/uploads", new { objectCode = "basedata.material", fileName, size }, CancellationToken);
        request.StatusCode.ShouldBe(HttpStatusCode.OK, await request.Content.ReadAsStringAsync(CancellationToken));
        var ticket = (await request.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var id = ticket["id"]!.GetValue<Guid>();
        fixture.Storage.Put(new Uri(ticket["upload"]!["url"]!.GetValue<string>()).AbsolutePath.TrimStart('/'), size);
        using var complete = await client.PostAsync($"/api/kernel/attachments/{id}/complete", null, CancellationToken);
        complete.StatusCode.ShouldBe(HttpStatusCode.OK, await complete.Content.ReadAsStringAsync(CancellationToken));
        return id;
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }
}
