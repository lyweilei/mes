using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>BOM 的展开与反查也要遵守明细行的字段权限（F-K07）：隐藏用量 / 损耗率的角色拿不到这些值，也不能由累计用量反推。</summary>
public class BomFieldAccessTests(BaseDataHostFixture fixture)
{
    private const string Boms = "/api/basedata/boms";
    private const string Materials = "/api/basedata/materials";

    private static readonly string[] _viewOnly = ["basedata.bom.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("qty")]
    [InlineData("lossRate")]
    public async Task ExpandAndWhereUsed_HideLineValuesTheRoleCannotSee(string hiddenField)
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var unit = await MaterialTestData.UnitAsync(setup, CancellationToken, "KG", "千克", scale: 2);
        var parent = await MaterialAsync(setup, "P-1", "成品", "self_made", unit);
        var child = await MaterialAsync(setup, "A-1", "子件", "purchased", unit);
        using var created = await setup.PostAsJsonAsync(Boms, new { values = new JsonObject { ["code"] = "BOM-1", ["parentMaterialId"] = parent, ["lines"] = new JsonArray(new JsonObject { ["childMaterialId"] = child, ["qty"] = "2", ["lossRate"] = "10", ["isKeyPart"] = true }) } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var bomId = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();

        var userId = await CreateUserAsync(setup);
        using var role = await setup.PostAsJsonAsync(
            "/api/kernel/roles",
            new { name = "受限查看", defaultScope = "all", permissions = _viewOnly, fieldRules = new[] { new { objectCode = "basedata.bom_line", fieldKey = hiddenField, access = "hidden" } } },
            CancellationToken);
        role.StatusCode.ShouldBe(HttpStatusCode.Created, await role.Content.ReadAsStringAsync(CancellationToken));
        var roleBody = (await role.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        using var assign = await setup.PutAsJsonAsync($"/api/kernel/roles/{roleBody["id"]}/users", new { userIds = new[] { userId }, version = roleBody["version"] }, CancellationToken);
        assign.StatusCode.ShouldBe(HttpStatusCode.OK, await assign.Content.ReadAsStringAsync(CancellationToken));
        using var restricted = fixture.CreateClient(tenantId, userId, enforcePermissions: true);

        var expanded = await restricted.GetFromJsonAsync<JsonObject>($"{Boms}/{bomId}/expand", CancellationToken);
        var node = expanded!["nodes"]!.AsArray().Single()!.AsObject();
        node[hiddenField].ShouldBeNull();
        node["cumulativeQty"].ShouldBeNull("累计用量由用量与损耗率推出，任一被隐藏都不能给");
        node["materialCode"]!.GetValue<string>().ShouldBe("A-1");

        var used = await restricted.GetFromJsonAsync<JsonObject>($"{Boms}/where-used/{child}", CancellationToken);
        var item = used!["items"]!.AsArray().Single()!.AsObject();
        item[hiddenField].ShouldBeNull();
        item["parentMaterialCode"]!.GetValue<string>().ShouldBe("P-1");
        item[hiddenField == "qty" ? "lossRate" : "qty"].ShouldNotBeNull();

        // 管理员（不受字段限制）仍能看到全部
        var full = await setup.GetFromJsonAsync<JsonObject>($"{Boms}/{bomId}/expand", CancellationToken);
        full!["nodes"]!.AsArray().Single()!["cumulativeQty"]!.GetValue<string>().ShouldBe("2.2");
    }

    private static async Task<Guid> MaterialAsync(HttpClient client, string code, string name, string type, Guid uom)
    {
        using var response = await client.PostAsJsonAsync(Materials, new { values = new { code, name, materialType = type, uomId = uom, status = "active" } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client)
    {
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var response = await client.PostAsJsonAsync("/api/basedata/users", new { values = new { account = "limited", name = "受限用户", phone } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }
}
