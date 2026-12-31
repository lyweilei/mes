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
            ids.Add(await MaterialTestData.CreateAsync(client, code, "电机安装支架", "self_made", uom, CancellationToken, extra: new { spec = "120×80×3" }));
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
        var materialId = await MaterialTestData.CreateAsync(client, "P-1", "成品", "self_made", uom, CancellationToken);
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

    /// <summary>QA-320 权限：没有任何权限的用户，管理类接口（模板、预览）与按对象的打印都被拒绝；字段清单要求设计权限。</summary>
    [Fact]
    public async Task UserWithoutPermissions_IsForbiddenOnDesignAndPrint()
    {
        var tenantId = await ProvisionAsync();
        using var client = fixture.CreateClient(tenantId, enforcePermissions: true);
        var layout = new { version = 2, paper = new { size = "A4", widthMm = 210, heightMm = 297 }, elements = Array.Empty<object>() };

        var responses = new[]
        {
            await client.GetAsync("/api/kernel/print/objects/basedata.material/templates", CancellationToken),
            await client.GetAsync("/api/kernel/print/objects/basedata.material/fields", CancellationToken),
            await client.PostAsJsonAsync("/api/kernel/print/objects/basedata.material/templates", new { name = "x", layout }, CancellationToken),
            await client.PostAsJsonAsync("/api/kernel/print/objects/basedata.material/preview", new { layout }, CancellationToken),
            await client.PostAsJsonAsync(Render, new { objectCode = "basedata.material", ids = new[] { Guid.CreateVersion7() } }, CancellationToken),
        };

        foreach (var response in responses)
        {
            using (response)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, response.RequestMessage!.RequestUri!.AbsolutePath);
            }
        }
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
        var users = await UserTestApi.ListAsync(setup, CancellationToken);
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
