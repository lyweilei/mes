using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>
/// 配置包验收（QA-402，PRD F-O05）：一个租户配好角色、自定义字段、表单、列表视图、编码规则、审批流、打印模板后导出配置包，
/// 导入新租户，两边「表现一致」——再对比没有差异、再导出的内容逐项相同、功能上可见可用。
/// 细节用例（差异、覆盖、并发摘要、发布行业模板、开通时选用）见 <see cref="ConfigPackageTests"/>。
/// </summary>
public sealed class ConfigPackageAcceptanceTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_800_000_000;
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static readonly string[] _sections = ["roles", "fields", "forms", "views", "numbering", "approval", "print"];

    [Fact]
    public async Task ExportedPackage_AppliedToNewTenant_BehavesTheSame()
    {
        var source = await NewTenantAsync();
        using (var sourceClient = await AdminClientAsync(source.Id))
        {
            await SeedAsync(sourceClient);
        }

        // 导出：每个分区都有内容，包里没有源租户的 ID
        var package = await ExportAsync(source.Id, "qa402-" + Guid.CreateVersion7().ToString("N")[..16]);
        var counts = package.Versions.Single().Sections.ToDictionary(item => item.Code, item => item.Count);
        foreach (var section in _sections)
        {
            counts.GetValueOrDefault(section).ShouldBeGreaterThanOrEqualTo(1, $"分区 {section} 没有导出内容");
        }

        // 导入前先看差异：全部是新增，确认后应用
        var target = await NewTenantAsync();
        using var ops = fixture.CreateOperatorClient();
        var diff = await DiffAsync(ops, package.Id, target.Id);
        diff.Changed.ShouldBe(0);
        foreach (var section in _sections)
        {
            diff.Sections.Single(item => item.Code == section).Added.ShouldBeGreaterThanOrEqualTo(1, $"分区 {section} 没有新增项");
        }

        var applied = await ops.PostAsJsonAsync($"/ops-api/config-packages/{package.Id}/versions/1/apply", new ApplyConfigPackageRequest(target.Id, diff.Digest), _json, CancellationToken);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(CancellationToken));

        // 一致性 1：再对比没有任何差异
        var after = await DiffAsync(ops, package.Id, target.Id);
        (after.Added, after.Changed).ShouldBe((0, 0));

        // 一致性 2：从目标租户再导出，内容与源租户的导出逐分区逐项相同
        var again = await ExportAsync(target.Id, "qa402-" + Guid.CreateVersion7().ToString("N")[..16]);
        var original = JsonNode.Parse(await ops.GetStringAsync($"/ops-api/config-packages/{package.Id}/versions/1/content", CancellationToken))!;
        var copy = JsonNode.Parse(await ops.GetStringAsync($"/ops-api/config-packages/{again.Id}/versions/1/content", CancellationToken))!;
        foreach (var section in _sections)
        {
            var left = SectionOf(original, section);
            var right = SectionOf(copy, section);
            left.ShouldNotBeNull($"源包缺少分区 {section}");
            JsonNode.DeepEquals(left, right).ShouldBeTrue($"分区 {section} 导入后与源租户不一致：\n源：{left}\n目标：{right}");
        }

        // 一致性 3：功能上可见可用
        using var sourceAdmin = await AdminClientAsync(source.Id);
        using var targetAdmin = await AdminClientAsync(target.Id);

        var fields = await targetAdmin.GetFromJsonAsync<List<JsonElement>>("/api/kernel/business-objects/basedata.material/fields", _json, CancellationToken);
        fields!.ShouldContain(item => item.GetProperty("key").GetString() == "ext.color");
        var form = await targetAdmin.GetFromJsonAsync<JsonElement>("/api/kernel/form-schemas/basedata.material?mode=create", _json, CancellationToken);
        form.GetProperty("fields").EnumerateArray().ShouldContain(item => item.GetProperty("key").GetString() == "ext.color");

        var views = await targetAdmin.GetFromJsonAsync<List<JsonElement>>("/api/kernel/list-views/basedata.material", _json, CancellationToken);
        views!.ShouldContain(item => item.GetProperty("name").GetString() == ViewName);

        var templates = await targetAdmin.GetFromJsonAsync<List<JsonElement>>("/api/kernel/print/objects/basedata.material/templates", _json, CancellationToken);
        templates!.ShouldContain(item => item.GetProperty("name").GetString() == TemplateName);

        // 编码规则：两个租户新建同类对象得到相同的编码
        (await CreateDefectItemCodeAsync(sourceAdmin)).ShouldBe("DF0001");
        (await CreateDefectItemCodeAsync(targetAdmin)).ShouldBe("DF0001");

        // 角色：目标租户的角色权限与源一致（ID 不同）
        var sourceRole = await RoleDetailAsync(sourceAdmin);
        var targetRole = await RoleDetailAsync(targetAdmin);
        targetRole.GetProperty("id").GetGuid().ShouldNotBe(sourceRole.GetProperty("id").GetGuid());
        targetRole.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()).Order().ShouldBe(sourceRole.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()).Order());

        // 不含业务数据：源租户建的不良品项不会出现在目标租户（目标租户这条是自己新建的第一条）
        var targetItems = await targetAdmin.PostAsJsonAsync("/api/basedata/defect-items/query", new { }, _json, CancellationToken);
        (await targetItems.Content.ReadFromJsonAsync<JsonElement>(_json, CancellationToken)).GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    private static readonly string[] _rolePermissions = ["kernel.role.view"];

    private const string RoleName = "质检员";
    private const string ViewName = "颜色视图";
    private const string TemplateName = "颜色标签";

    private static JsonNode? SectionOf(JsonNode content, string section) => content["sections"]?[section] ?? content[section];

    private static async Task SeedAsync(HttpClient client)
    {
        var role = await client.PostAsJsonAsync("/api/kernel/roles", new { name = RoleName, description = "负责检验", defaultScope = "department", permissions = _rolePermissions }, _json, CancellationToken);
        role.StatusCode.ShouldBe(HttpStatusCode.Created, await role.Content.ReadAsStringAsync(CancellationToken));
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>(_json, CancellationToken)).GetProperty("id").GetGuid();

        (await client.PostAsJsonAsync("/api/kernel/business-objects/basedata.material/fields", new { code = "color", type = "text", name = "颜色", filterable = true }, _json, CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var form = await client.PostAsJsonAsync(
            "/api/kernel/business-objects/basedata.material/forms",
            new { name = "颜色表单", isDefault = true, columns = 2, groups = new[] { new { code = "basic", title = "基本", fields = new[] { new { key = "code" }, new { key = "name" }, new { key = "ext.color" } } } } },
            _json,
            CancellationToken);
        form.StatusCode.ShouldBe(HttpStatusCode.Created, await form.Content.ReadAsStringAsync(CancellationToken));

        var view = await client.PostAsJsonAsync(
            "/api/kernel/list-views/basedata.material",
            new { scope = "public", name = ViewName, columns = new[] { new { key = "code" }, new { key = "ext.color" } }, sort = new[] { new { field = "code", direction = "desc" } } },
            _json,
            CancellationToken);
        view.StatusCode.ShouldBe(HttpStatusCode.Created, await view.Content.ReadAsStringAsync(CancellationToken));

        var numbering = await client.PutAsJsonAsync(
            "/api/kernel/numbering/objects/basedata.defect_item/rule",
            new { mode = "auto", segments = new object[] { new { kind = "prefix", text = "DF" }, new { kind = "serial", length = 4, start = 1, reset = "never" } } },
            _json,
            CancellationToken);
        numbering.StatusCode.ShouldBe(HttpStatusCode.OK, await numbering.Content.ReadAsStringAsync(CancellationToken));

        var flow = await client.PutAsJsonAsync(
            "/api/kernel/approval/flows/basedata.bom", new { isEnabled = true, nodes = new object[] { new { kind = "role", signMode = "any", roleId } } }, _json, CancellationToken);
        flow.StatusCode.ShouldBe(HttpStatusCode.OK, await flow.Content.ReadAsStringAsync(CancellationToken));

        var print = await client.PostAsJsonAsync(
            "/api/kernel/print/objects/basedata.material/templates",
            new
            {
                name = TemplateName,
                isDefault = false,
                layout = new
                {
                    version = 2,
                    paper = new { size = "custom", widthMm = 60, heightMm = 40, margin = new { top = 2, bottom = 2, left = 2, right = 2 } },
                    elements = new object[] { new { id = "n", type = "text", x = 2, y = 2, width = 40, height = 6, content = "名称：{{name}}" } },
                },
            },
            _json,
            CancellationToken);
        print.StatusCode.ShouldBe(HttpStatusCode.Created, await print.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<string> CreateDefectItemCodeAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/basedata/defect-items", new { values = new { name = "划伤" } }, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_json, CancellationToken)).GetProperty("values").GetProperty("code").GetString()!;
    }

    private static async Task<JsonElement> RoleDetailAsync(HttpClient client)
    {
        var roles = await client.GetFromJsonAsync<List<JsonElement>>("/api/kernel/roles", _json, CancellationToken);
        var id = roles!.Single(item => item.GetProperty("name").GetString() == RoleName).GetProperty("id").GetGuid();
        return await client.GetFromJsonAsync<JsonElement>($"/api/kernel/roles/{id}", _json, CancellationToken);
    }

    private async Task<TenantDto> NewTenantAsync()
    {
        using var client = fixture.CreateOperatorClient();
        var phone = $"1{Interlocked.Increment(ref _phoneSeed):D10}";
        var request = new CreateTenantRequest("配置包验收工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "配置包验收工厂", null, null, null, null, null, phone, [], 20, null, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!;
    }

    private async Task<HttpClient> AdminClientAsync(Guid tenantId)
    {
        var adminId = await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<Guid>($"SELECT user_id AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenantId}")
            .SingleAsync(CancellationToken));
        return fixture.CreateTenantClient(tenantId, adminId);
    }

    private async Task<ConfigPackageDto> ExportAsync(Guid tenantId, string code)
    {
        using var ops = fixture.CreateOperatorClient();
        var response = await ops.PostAsJsonAsync("/ops-api/config-packages/export", new ExportConfigPackageRequest(tenantId, code, "验收模板", "QA-402", "v1"), _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<ConfigPackageDto>(_json, CancellationToken))!;
    }

    private static async Task<ConfigDiffDto> DiffAsync(HttpClient ops, Guid packageId, Guid tenantId)
    {
        var response = await ops.PostAsJsonAsync($"/ops-api/config-packages/{packageId}/versions/1/diff", new ConfigDiffRequest(tenantId), _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<ConfigDiffDto>(_json, CancellationToken))!;
    }
}
