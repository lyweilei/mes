using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>预置打印模板（FE-306，F-K08）：租户开通时写入物料二维码标签与工艺路线卡，并能用真实数据渲染成 PDF。</summary>
public class PresetPrintTemplateTests(BaseDataHostFixture fixture)
{
    private const string Render = "/api/kernel/print/render";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Provisioning_WritesDefaultPresetTemplates()
    {
        var tenantId = await ProvisionAsync();
        using var client = await AdminClientAsync(tenantId);

        var material = await TemplatesOfAsync(client, "basedata.material");
        var routing = await TemplatesOfAsync(client, "basedata.routing");
        material.Select(item => (item["name"]!.GetValue<string>(), item["isDefault"]!.GetValue<bool>())).ShouldBe([("物料二维码标签", true)]);
        routing.Select(item => (item["name"]!.GetValue<string>(), item["isDefault"]!.GetValue<bool>())).ShouldBe([("工艺路线卡", true)]);
    }

    [Fact]
    public async Task MaterialLabel_RendersPdf_WithDefaultTemplate()
    {
        var tenantId = await ProvisionAsync();
        using var client = await AdminClientAsync(tenantId);
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var ids = new List<Guid>();
        foreach (var code in new[] { "M-LABEL-1", "M-LABEL-2" })
        {
            using var created = await client.PostAsJsonAsync("/api/basedata/materials", new { values = new { code, name = "电机安装支架", spec = "120×80×3", materialType = "self_made", uomId = uom, status = "active" } }, CancellationToken);
            created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
            ids.Add((await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>());
        }

        using var response = await client.PostAsJsonAsync(Render, new { objectCode = "basedata.material", ids }, CancellationToken);

        await ShouldBePdfAsync(response);
    }

    [Fact]
    public async Task RoutingCard_RendersPdf_WithDefaultTemplate()
    {
        var tenantId = await ProvisionAsync();
        using var client = await AdminClientAsync(tenantId);
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        using var material = await client.PostAsJsonAsync("/api/basedata/materials", new { values = new { code = "P-1", name = "成品", materialType = "self_made", uomId = uom, status = "active" } }, CancellationToken);
        var materialId = (await material.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var process = await client.PostAsJsonAsync("/api/basedata/processes", new { values = new { code = "OP-10", name = "车削", processingType = "self_made" } }, CancellationToken);
        var processId = (await process.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();

        var steps = new JsonArray([.. Enumerable.Range(0, 3).Select(index => (JsonNode)new JsonObject
        {
            ["processId"] = processId,
            ["setupHours"] = "10",
            ["unitHours"] = "0.5",
            ["standardBatch"] = "4",
            ["remark"] = $"第 {index + 1} 道",
        })]);
        var values = new JsonObject
        {
            ["code"] = "RT-CARD-1",
            ["name"] = "主路线",
            ["materials"] = new JsonArray(new JsonObject { ["materialId"] = materialId }),
            ["steps"] = steps,
        };
        using var created = await client.PostAsJsonAsync("/api/basedata/routings", new { values }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var routingId = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();

        using var response = await client.PostAsJsonAsync(Render, new { objectCode = "basedata.routing", ids = new[] { routingId } }, CancellationToken);

        await ShouldBePdfAsync(response);
    }

    private async Task<Guid> ProvisionAsync()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        return tenantId;
    }

    private async Task<HttpClient> AdminClientAsync(Guid tenantId)
    {
        using var setup = fixture.CreateClient(tenantId);
        var users = await setup.GetFromJsonAsync<JsonObject>("/api/basedata/users?pageSize=100", CancellationToken);
        var adminId = users!["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
        return fixture.CreateClient(tenantId, adminId, enforcePermissions: true);
    }

    private static async Task<List<JsonNode>> TemplatesOfAsync(HttpClient client, string objectCode)
    {
        var list = await client.GetFromJsonAsync<JsonArray>($"/api/kernel/print/objects/{objectCode}/templates", CancellationToken);
        return [.. list!.Select(item => item!)];
    }

    private static async Task ShouldBePdfAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        Encoding.ASCII.GetString(bytes, 0, 5).ShouldBe("%PDF-");
    }
}
