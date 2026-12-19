using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>自定义引用字段（F-K01，BE-110）：创建、目标限制、保存时的存在性校验、列表显示名与筛选。</summary>
public class CustomReferenceFieldTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReferenceTargets_ListsDeclaredObjects()
    {
        using var client = fixture.CreateClient();

        var targets = await client.GetFromJsonAsync<JsonArray>("/api/kernel/reference-targets", CancellationToken);

        targets!.Select(item => item!["objectCode"]!.GetValue<string>()).ShouldBe(["basedata.defect_item", "basedata.department", "basedata.equipment_type", "basedata.material", "basedata.material_category", "basedata.process", "basedata.routing", "basedata.unit", "basedata.user"], ignoreOrder: true);
    }

    [Fact]
    public async Task CreateReferenceField_WithKnownTarget_ExposesLookupInSchema()
    {
        using var client = fixture.CreateClient();

        using var created = await client.PostAsJsonAsync(Fields, new { code = "aux_unit", type = "reference", referenceObject = "basedata.unit", name = "辅助单位", filterable = true }, CancellationToken);

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var field = await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);
        field!["type"]!.GetValue<string>().ShouldBe("reference");
        field["reference"]!["lookupUrl"]!.GetValue<string>().ShouldBe("/api/basedata/units/lookup");

        var form = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.material?mode=create", CancellationToken);
        var custom = form!["fields"]!.AsArray().Single(item => item!["key"]!.GetValue<string>() == "ext.aux_unit")!;
        custom["reference"]!["objectCode"]!.GetValue<string>().ShouldBe("basedata.unit");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("basedata.nothing")]
    public async Task CreateReferenceField_WithMissingOrUnknownTarget_ReturnsValidationError(string? target)
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Fields, new { code = "aux_unit", type = "reference", referenceObject = target, name = "辅助单位" }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(CancellationToken));
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("referenceObject");
    }

    [Fact]
    public async Task SaveMaterial_WithReferenceValue_ChecksExistence_AndShowsDisplayInList()
    {
        using var client = fixture.CreateClient();
        using var field = await client.PostAsJsonAsync(Fields, new { code = "aux_unit", type = "reference", referenceObject = "basedata.unit", name = "辅助单位", filterable = true }, CancellationToken);
        field.EnsureSuccessStatusCode();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);

        using var missing = await client.PostAsJsonAsync(
            Materials,
            Values(new { code = "M-1", name = "a", materialType = "self_made", uomId = uom, ext = new { aux_unit = Guid.CreateVersion7() } }),
            CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await missing.Content.ReadAsStringAsync(CancellationToken));
        (await missing.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ext.aux_unit");

        using var ok = await client.PostAsJsonAsync(
            Materials,
            Values(new { code = "M-2", name = "b", materialType = "self_made", uomId = uom, ext = new { aux_unit = uom } }),
            CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync(CancellationToken));
        var created = await ok.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);
        created!["display"]!["ext.aux_unit"]!.GetValue<string>().ShouldBe("个");

        using var query = await client.PostAsJsonAsync(Materials + "/query", new { filters = new[] { new { field = "ext.aux_unit", @operator = "eq", value = uom.ToString() } } }, CancellationToken);
        query.StatusCode.ShouldBe(HttpStatusCode.OK, await query.Content.ReadAsStringAsync(CancellationToken));
        var rows = (await query.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["items"]!.AsArray();
        rows.ShouldHaveSingleItem()!["display"]!["ext.aux_unit"]!.GetValue<string>().ShouldBe("个");
    }

    [Fact]
    public async Task UpdateReferenceField_CannotChangeTypeOrKeepsTarget()
    {
        using var client = fixture.CreateClient();
        using var created = await client.PostAsJsonAsync(Fields, new { code = "aux_unit", type = "reference", referenceObject = "basedata.unit", name = "辅助单位" }, CancellationToken);
        var field = await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);

        using var changed = await client.PutAsJsonAsync(Fields + "/ext.aux_unit", new { version = field!["version"]!.GetValue<long>(), type = "text", name = "辅助单位" }, CancellationToken);

        changed.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await changed.Content.ReadAsStringAsync(CancellationToken));
        (await changed.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("kernel.field.type_immutable");
    }

    private static object Values(object values) => new { values };
}
