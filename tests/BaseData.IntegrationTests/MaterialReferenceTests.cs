using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>物料（F-B03，BE-115）引用字段：物料分类、计量单位、编码规则分类段、候选项接口与删除保护。</summary>
public class MaterialReferenceTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Categories = "/api/basedata/material-categories";
    private const string Units = "/api/basedata/units";
    private const string Rule = "/api/kernel/numbering/objects/basedata.material/rule";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_WithCategoryAndAttributes_ReturnsDisplayNames_AndListShowsThem()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var category = await CreateCategoryAsync(client, "STRUCT", "结构件");

        var created = await CreateAsync(client, new { code = "M-1", name = "支架", spec = "100x20", categoryId = category, materialType = "purchased", uomId = uom, status = "active" });

        created["values"]!["categoryId"]!.GetValue<Guid>().ShouldBe(category);
        created["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        created["display"]!["categoryId"]!.GetValue<string>().ShouldBe("结构件");
        created["display"]!["uomId"]!.GetValue<string>().ShouldBe("个");

        using var query = await client.PostAsJsonAsync(Materials + "/query", new { filters = new[] { new { field = "categoryId", @operator = "eq", value = category.ToString() } } }, CancellationToken);
        query.StatusCode.ShouldBe(HttpStatusCode.OK, await query.Content.ReadAsStringAsync(CancellationToken));
        var result = await query.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);
        var row = result!["items"]!.AsArray().ShouldHaveSingleItem()!;
        row["values"]!["spec"]!.GetValue<string>().ShouldBe("100x20");
        row["display"]!["categoryId"]!.GetValue<string>().ShouldBe("结构件");
        row["display"]!["uomId"]!.GetValue<string>().ShouldBe("个");
    }

    [Fact]
    public async Task Query_ByCategoryAndCustomField_ReturnsMatchingMaterial()
    {
        // PRD F-B03 验收：物料分类 = 结构件 且 客户料号包含 X
        using var client = fixture.CreateClient();
        using var field = await client.PostAsJsonAsync(Fields, new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true }, CancellationToken);
        field.EnsureSuccessStatusCode();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var struct1 = await CreateCategoryAsync(client, "STRUCT", "结构件");
        var other = await CreateCategoryAsync(client, "ELEC", "电气件");
        await CreateAsync(client, new { code = "M-1", name = "a", categoryId = struct1, materialType = "self_made", uomId = uom, ext = new { customer_part_no = "XA-1" } });
        await CreateAsync(client, new { code = "M-2", name = "b", categoryId = struct1, materialType = "self_made", uomId = uom, ext = new { customer_part_no = "YB-2" } });
        await CreateAsync(client, new { code = "M-3", name = "c", categoryId = other, materialType = "self_made", uomId = uom, ext = new { customer_part_no = "XA-3" } });

        using var response = await client.PostAsJsonAsync(
            Materials + "/query",
            new
            {
                filters = new[]
                {
                    new { field = "categoryId", @operator = "eq", value = struct1.ToString() },
                    new { field = "ext.customer_part_no", @operator = "contains", value = "x" },
                },
            },
            CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);
        result!["items"]!.AsArray().Select(item => item!["values"]!["code"]!.GetValue<string>()).ShouldBe(["M-1"]);
    }

    [Fact]
    public async Task Create_WithUnknownCategoryOrUnit_ReturnsReferenceInvalid()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);

        using var badCategory = await PostAsync(client, new { code = "M-1", name = "a", categoryId = Guid.CreateVersion7(), materialType = "self_made", uomId = uom });
        var problem = await ReadProblemAsync(badCategory, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().ShouldHaveSingleItem()!["field"]!.GetValue<string>().ShouldBe("categoryId");

        using var badUnit = await PostAsync(client, new { code = "M-1", name = "a", materialType = "self_made", uomId = Guid.CreateVersion7() });
        problem = await ReadProblemAsync(badUnit, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().ShouldHaveSingleItem()!["field"]!.GetValue<string>().ShouldBe("uomId");
    }

    [Fact]
    public async Task Create_WithInvalidMaterialTypeOrStatus_ReturnsOptionInvalid()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);

        using var response = await PostAsync(client, new { code = "M-1", name = "a", materialType = "unknown", uomId = uom, status = "gone" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").Order(StringComparer.Ordinal)
            .ShouldBe(["materialType:validation.option_invalid", "status:validation.option_invalid"]);
    }

    [Fact]
    public async Task Create_WithDisabledUnit_IsRejected_ButExistingMaterialKeepsIt()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var material = await CreateAsync(client, new { code = "M-1", name = "a", materialType = "self_made", uomId = uom });
        await SetUnitEnabledAsync(client, uom, enabled: false);

        using var response = await PostAsync(client, new { code = "M-2", name = "b", materialType = "self_made", uomId = uom });
        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.record.disabled");

        // 已有物料继续使用停用的单位，且仍显示名称；不改单位的修改照常成功
        using var update = await client.PutAsJsonAsync(
            $"{Materials}/{material["id"]}", new { version = material["version"], values = new { name = "改名", uomId = uom } }, CancellationToken);
        update.StatusCode.ShouldBe(HttpStatusCode.OK, await update.Content.ReadAsStringAsync(CancellationToken));
        (await update.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["display"]!["uomId"]!.GetValue<string>().ShouldBe("个");
    }

    [Fact]
    public async Task Update_ChangesCategoryUnitAndStatus_AndClearsCategory()
    {
        using var client = fixture.CreateClient();
        var pcs = await MaterialTestData.UnitAsync(client, CancellationToken);
        var kg = await MaterialTestData.UnitAsync(client, CancellationToken, "KG", "千克");
        var category = await CreateCategoryAsync(client, "C-1", "分类一");
        var material = await CreateAsync(client, new { code = "M-1", name = "a", categoryId = category, materialType = "self_made", uomId = pcs });

        using var changed = await client.PutAsJsonAsync(
            $"{Materials}/{material["id"]}",
            new { version = material["version"], values = new { materialType = "outsourced", uomId = kg, status = "active", categoryId = (Guid?)null } },
            CancellationToken);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(CancellationToken));
        var values = (await changed.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!;
        values["materialType"]!.GetValue<string>().ShouldBe("outsourced");
        values["uomId"]!.GetValue<Guid>().ShouldBe(kg);
        values["status"]!.GetValue<string>().ShouldBe("active");
        values["categoryId"].ShouldBeNull();
    }

    [Fact]
    public async Task Delete_CategoryOrUnitUsedByMaterial_IsRejected()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var category = await CreateCategoryAsync(client, "C-1", "分类一");
        var material = await CreateAsync(client, new { code = "M-1", name = "a", categoryId = category, materialType = "self_made", uomId = uom });

        using var deleteCategory = await client.DeleteAsync($"{Categories}/{category}", CancellationToken);
        await ReadProblemAsync(deleteCategory, HttpStatusCode.UnprocessableEntity, "common.record.referenced");
        using var deleteUnit = await client.DeleteAsync($"{Units}/{uom}", CancellationToken);
        await ReadProblemAsync(deleteUnit, HttpStatusCode.UnprocessableEntity, "common.record.referenced");

        using var deleteMaterial = await client.DeleteAsync($"{Materials}/{material["id"]}", CancellationToken);
        deleteMaterial.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var deleteCategoryAgain = await client.DeleteAsync($"{Categories}/{category}", CancellationToken);
        deleteCategoryAgain.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var deleteUnitAgain = await client.DeleteAsync($"{Units}/{uom}", CancellationToken);
        deleteUnitAgain.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Create_WithAutoNumbering_UsesCategoryCodeSegment()
    {
        using var client = fixture.CreateClient();
        using var rule = await client.PutAsJsonAsync(
            Rule,
            new { mode = "auto", segments = new object[] { new { kind = "prefix", text = "M" }, new { kind = "category", categoryKey = "category" }, new { kind = "serial", length = 3, reset = "never" } } },
            CancellationToken);
        rule.EnsureSuccessStatusCode();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var category = await CreateCategoryAsync(client, "STRUCT", "结构件", codeSegment: "JGJ");

        var first = await CreateAsync(client, new { name = "a", categoryId = category, materialType = "self_made", uomId = uom });
        var second = await CreateAsync(client, new { code = "IGNORED", name = "b", categoryId = category, materialType = "self_made", uomId = uom });

        first["values"]!["code"]!.GetValue<string>().ShouldBe("MJGJ001");
        second["values"]!["code"]!.GetValue<string>().ShouldBe("MJGJ002");

        // 分类段缺值（没选分类）时无法生成编码，也不能白占号
        using var noCategory = await PostAsync(client, new { name = "c", materialType = "self_made", uomId = uom });
        await ReadProblemAsync(noCategory, HttpStatusCode.UnprocessableEntity, "kernel.numbering.category_required");
    }

    [Fact]
    public async Task Create_ManualNumbering_WithoutCode_ReportsCodeTogetherWithOtherErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await PostAsync(client, new { name = "a" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => error!["field"]!.GetValue<string>()).Order(StringComparer.Ordinal)
            .ShouldBe(["code", "materialType", "uomId"]);
    }

    [Fact]
    public async Task Lookup_ReturnsEnabledUnitsAndAllCategories_FilteredByKeyword()
    {
        using var client = fixture.CreateClient();
        var pcs = await MaterialTestData.UnitAsync(client, CancellationToken);
        var kg = await MaterialTestData.UnitAsync(client, CancellationToken, "KG", "千克");
        await SetUnitEnabledAsync(client, kg, enabled: false);
        await CreateCategoryAsync(client, "STRUCT", "结构件");
        await CreateCategoryAsync(client, "ELEC", "电气件");

        var units = await client.GetFromJsonAsync<JsonObject>(Units + "/lookup", CancellationToken);
        units!["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>()).ShouldBe([pcs]);
        units["total"]!.GetValue<long>().ShouldBe(1);

        var categories = await client.GetFromJsonAsync<JsonObject>(Categories + "/lookup?keyword=结构&pageSize=5", CancellationToken);
        categories!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldBe(["结构件"]);
        categories["pageSize"]!.GetValue<int>().ShouldBe(5);

        var wildcard = await client.GetFromJsonAsync<JsonObject>(Categories + "/lookup?keyword=%25", CancellationToken);
        wildcard!["total"]!.GetValue<long>().ShouldBe(0); // 通配符按字面匹配，不会匹配全部
    }

    [Fact]
    public async Task Lookup_OfAnotherTenant_IsNotVisible()
    {
        using var owner = fixture.CreateClient();
        await CreateCategoryAsync(owner, "STRUCT", "结构件");
        using var other = fixture.CreateClient();

        var categories = await other.GetFromJsonAsync<JsonObject>(Categories + "/lookup", CancellationToken);

        categories!["items"]!.AsArray().ShouldBeEmpty();
    }

    private static async Task<Guid> CreateCategoryAsync(HttpClient client, string code, string name, string? codeSegment = null)
    {
        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code, name, codeSegment } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task SetUnitEnabledAsync(HttpClient client, Guid unitId, bool enabled)
    {
        var unit = await client.GetFromJsonAsync<JsonObject>($"{Units}/{unitId}", CancellationToken);
        using var response = await client.PutAsJsonAsync(
            $"{Units}/{unitId}",
            new
            {
                version = unit!["version"],
                values = new { code = unit["values"]!["code"], name = unit["values"]!["name"], scale = unit["values"]!["scale"], rounding = unit["values"]!["rounding"], status = enabled ? "active" : "disabled" },
            },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object values) =>
        client.PostAsJsonAsync(Materials, new { values }, CancellationToken);

    private static async Task<JsonObject> CreateAsync(HttpClient client, object values)
    {
        using var response = await PostAsync(client, values);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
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
