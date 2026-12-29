using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Kernel.Schemas;

using SortDirection = Platform.Kernel.Schemas.SortDirection;

namespace BaseData.IntegrationTests;

/// <summary>物料列表查询（BE-010，PRD F-K03 / F-B03）与列表 Schema 接口，在真实宿主 + PostgreSQL 上执行。每个用例用新租户。</summary>
public class MaterialQueryTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Query = "/api/basedata/materials/query";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";
    private const string ListSchemaPath = "/api/kernel/list-schemas/basedata.material";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListSchema_ContainsSystemAndCustomFields_AndPassesSchemaChecker()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true });
        await CreateFieldAsync(client, new { code = "colors", type = "multiSelect", name = "颜色", filterable = true, options = Options("red", "blue") });
        await CreateFieldAsync(client, new { code = "remark", type = "textarea", name = "备注", listVisible = false, exportable = false });

        var schema = (await client.GetFromJsonAsync<ListSchema>(ListSchemaPath, SchemaJson.Options, CancellationToken)).ShouldNotBeNull();

        SchemaChecker.CheckListSchema(schema).ShouldBeEmpty();
        schema.ObjectCode.ShouldBe("basedata.material");
        schema.ListCode.ShouldBe("basedata.material.default");
        string[] expected = ["code", "name", "spec", "materialType", "uomId", "defaultRoutingId", "status", "ext.customer_part_no", "ext.colors", "createdBy", "createdAt", "updatedBy", "updatedAt"];
        schema.Fields.Select(field => field.Key).ShouldBe(expected);
        schema.Columns.Select(column => column.Key).ShouldBe(expected);
        schema.DefaultSort.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(new SortSpec { Field = "code", Direction = SortDirection.Asc });
        schema.DefaultPageSize.ShouldBe(20);
        schema.PageSizes.ShouldBe([20, 50, 100, 200]);

        var code = schema.Fields.Single(field => field.Key == "code");
        code.LabelKey.ShouldBe("field.basedata.material.code");
        code.Sortable.ShouldBe(true);
        code.Operators.ShouldBe(FilterOperatorMatrix.ByType[FieldType.Text]);

        var colors = schema.Fields.Single(field => field.Key == "ext.colors");
        colors.Label.ShouldBe("颜色");
        colors.Sortable.ShouldBeNull("多选不可排序（契约 §7.3）");
        colors.Options.ShouldNotBeNull().Select(option => option.Value).ShouldBe(["red", "blue"]);
    }

    [Fact]
    public async Task ListSchema_UnknownObject_ReturnsNotFound()
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/kernel/list-schemas/basedata.nothing", UriKind.Relative), CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.NotFound, "common.resource.not_found");
    }

    [Fact]
    public async Task Query_CustomFieldContains_IsCaseInsensitive_AndCombinesWithSystemFilter()
    {
        // PRD F-B03 验收：按自定义字段「客户料号」包含 X 筛选
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true });
        await CreateAsync(client, "M-0101", "底板", new { customer_part_no = "XA-101" });
        await CreateAsync(client, "M-0102", "侧板", new { customer_part_no = "xa-102" });
        await CreateAsync(client, "M-0103", "侧板支架", new { customer_part_no = "YB-103" });
        await CreateAsync(client, "M-0104", "顶板");

        var all = await QueryAsync(client, new { filters = new[] { Filter("ext.customer_part_no", "contains", "X") } });
        Codes(all).ShouldBe(["M-0101", "M-0102"]);
        all["total"]!.GetValue<long>().ShouldBe(2);

        var combined = await QueryAsync(client, new
        {
            filters = new[] { Filter("ext.customer_part_no", "contains", "x"), Filter("name", "contains", "侧板") },
        });
        Codes(combined).ShouldBe(["M-0102"]);
        var row = combined["items"]!.AsArray().Single()!;
        var values = row["values"]!;
        values["code"]!.GetValue<string>().ShouldBe("M-0102");
        values["createdBy"]!.GetValue<Guid>().ShouldNotBe(Guid.Empty);
        values["updatedBy"]!.GetValue<Guid>().ShouldBe(values["createdBy"]!.GetValue<Guid>());
        values["createdAt"]!.GetValue<DateTimeOffset>().ShouldBe(values["updatedAt"]!.GetValue<DateTimeOffset>());
        values["name"]!.GetValue<string>().ShouldBe("侧板");
        values["materialType"]!.GetValue<string>().ShouldBe("self_made");
        values["status"]!.GetValue<string>().ShouldBe("draft");
        values["ext"]!["customer_part_no"]!.GetValue<string>().ShouldBe("xa-102");
        row["display"]!["uomId"]!.GetValue<string>().ShouldBe("个");
        row["version"].ShouldBeNull();
    }

    [Fact]
    public async Task Query_SortAndPaging_ReturnsPageAndTotal()
    {
        using var client = fixture.CreateClient();
        foreach (var code in Strings("M-3", "M-1", "M-5", "M-2", "M-4"))
        {
            await CreateAsync(client, code);
        }

        var defaultSort = await QueryAsync(client, new { pageSize = 2 });
        Codes(defaultSort).ShouldBe(["M-1", "M-2"]);
        defaultSort["total"]!.GetValue<long>().ShouldBe(5);
        defaultSort["page"]!.GetValue<int>().ShouldBe(1);
        defaultSort["pageSize"]!.GetValue<int>().ShouldBe(2);

        var desc = await QueryAsync(client, new { sort = new[] { new { field = "code", direction = "desc" } }, page = 2, pageSize = 2 });
        Codes(desc).ShouldBe(["M-3", "M-2"]);
        desc["total"]!.GetValue<long>().ShouldBe(5);

        var beyond = await QueryAsync(client, new { page = 9, pageSize = 2 });
        Codes(beyond).ShouldBeEmpty();
        beyond["total"]!.GetValue<long>().ShouldBe(5);
    }

    [Fact]
    public async Task Query_SortByCustomField_PutsEmptyLastInBothDirections_WithIdTiebreak()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "safety_stock", type = "decimal", name = "安全库存", scale = 3 });
        await CreateAsync(client, "M-A", ext: new { safety_stock = "9.5" });
        await CreateAsync(client, "M-B", ext: new { safety_stock = "10" });
        await CreateAsync(client, "M-C");
        await CreateAsync(client, "M-D", ext: new { safety_stock = "10.000" });

        // 小数按数值排序（"9.5" < "10"），而不是按字符串
        var asc = await QueryAsync(client, new { sort = new[] { new { field = "ext.safety_stock", direction = "asc" } } });
        Codes(asc).ShouldBe(["M-A", "M-B", "M-D", "M-C"]);

        var desc = await QueryAsync(client, new { sort = new[] { new { field = "ext.safety_stock", direction = "desc" } } });
        Codes(desc).ShouldBe(["M-B", "M-D", "M-A", "M-C"]);
    }

    [Fact]
    public async Task Query_TextOperators_FollowContractSemantics()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "batch", type = "text", name = "批次", filterable = true });
        await CreateAsync(client, "A_1", ext: new { batch = "B1" });
        await CreateAsync(client, "AB1", ext: new { batch = "" });
        await CreateAsync(client, "A%2", ext: new { batch = "b2" });
        await CreateAsync(client, "C-1");

        // LIKE 通配符按字面量匹配（契约 §7.2：后端转义 % _ \）
        (await FilterAsync(client, "code", "contains", "_")).ShouldBe(["A_1"]);
        (await FilterAsync(client, "code", "contains", "%")).ShouldBe(["A%2"]);
        (await FilterAsync(client, "code", "startsWith", "a")).ShouldBe(["A%2", "AB1", "A_1"]);
        (await FilterAsync(client, "code", "eq", "a_1")).ShouldBeEmpty("等于区分大小写");
        (await FilterAsync(client, "code", "in", Strings("A_1", "C-1", "nothing"))).ShouldBe(["A_1", "C-1"]);
        (await FilterAsync(client, "code", "notContains", "A")).ShouldBe(["C-1"]);

        // 自定义文本：等于区分大小写；ne / notContains 不含空值（null 与空字符串）
        (await FilterAsync(client, "ext.batch", "eq", "B1")).ShouldBe(["A_1"]);
        (await FilterAsync(client, "ext.batch", "ne", "B1")).ShouldBe(["A%2"]);
        (await FilterAsync(client, "ext.batch", "notContains", "1")).ShouldBe(["A%2"]);
        (await FilterAsync(client, "ext.batch", "startsWith", "b")).ShouldBe(["A%2", "A_1"]);
        (await FilterAsync(client, "ext.batch", "in", Strings("b2", "B1"))).ShouldBe(["A%2", "A_1"]);
        (await FilterAsync(client, "ext.batch", "isEmpty", null)).ShouldBe(["AB1", "C-1"]);
        (await FilterAsync(client, "ext.batch", "isNotEmpty", null)).ShouldBe(["A%2", "A_1"]);
    }

    [Fact]
    public async Task Query_NumberDateAndSwitchOperators_OnCustomFields()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "qty", type = "integer", name = "数量", filterable = true });
        await CreateFieldAsync(client, new { code = "price", type = "decimal", name = "单价", filterable = true, scale = 3 });
        await CreateFieldAsync(client, new { code = "supply_date", type = "date", name = "供货日期", filterable = true });
        await CreateFieldAsync(client, new { code = "checked_at", type = "datetime", name = "检验时间", filterable = true });
        await CreateFieldAsync(client, new { code = "key_part", type = "switch", name = "关键件", filterable = true });
        await CreateAsync(client, "M-1", ext: new { qty = 5, price = "10", supply_date = "2026-12-01", checked_at = "2026-12-01T08:00:00+08:00", key_part = true });
        await CreateAsync(client, "M-2", ext: new { qty = 10, price = "10.500", supply_date = "2026-12-10", checked_at = "2026-12-02T00:00:00Z", key_part = false });
        await CreateAsync(client, "M-3", ext: new { qty = 15, price = "9.99", supply_date = "2027-01-01" });

        (await FilterAsync(client, "ext.qty", "eq", 10)).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.qty", "ne", 10)).ShouldBe(["M-1", "M-3"]);
        (await FilterAsync(client, "ext.qty", "gt", 5)).ShouldBe(["M-2", "M-3"]);
        (await FilterAsync(client, "ext.qty", "lte", 10)).ShouldBe(["M-1", "M-2"]);
        (await FilterAsync(client, "ext.qty", "between", Range(6, null))).ShouldBe(["M-2", "M-3"]);

        // 小数按数值比较："10" 等于 "10.000"，"9.99" < "10"
        (await FilterAsync(client, "ext.price", "eq", "10.000")).ShouldBe(["M-1"]);
        (await FilterAsync(client, "ext.price", "between", Strings("9.99", "10"))).ShouldBe(["M-1", "M-3"]);
        (await FilterAsync(client, "ext.price", "gte", "10.1")).ShouldBe(["M-2"]);

        // 日期两端都含
        (await FilterAsync(client, "ext.supply_date", "between", Strings("2026-12-01", "2026-12-10"))).ShouldBe(["M-1", "M-2"]);
        (await FilterAsync(client, "ext.supply_date", "eq", "2027-01-01")).ShouldBe(["M-3"]);
        (await FilterAsync(client, "ext.supply_date", "lte", "2026-12-09")).ShouldBe(["M-1"]);

        // 日期时间左闭右开，按时刻比较（不同偏移）：M-1 为 2026-12-01T00:00Z
        (await FilterAsync(client, "ext.checked_at", "between", Strings("2026-12-01T00:00:00Z", "2026-12-02T08:00:00+08:00"))).ShouldBe(["M-1"]);
        (await FilterAsync(client, "ext.checked_at", "gte", "2026-12-01T08:00:01+08:00")).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.checked_at", "isEmpty", null)).ShouldBe(["M-3"]);

        (await FilterAsync(client, "ext.key_part", "eq", true)).ShouldBe(["M-1"]);
        (await FilterAsync(client, "ext.key_part", "eq", false)).ShouldBe(["M-2"]);
    }

    [Fact]
    public async Task Query_SelectAndMultiSelectOperators_OnCustomFields()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "grade", type = "select", name = "等级", filterable = true, options = Options("a", "b", "c") });
        await CreateFieldAsync(client, new { code = "colors", type = "multiSelect", name = "颜色", filterable = true, options = Options("red", "blue", "black") });
        await CreateAsync(client, "M-1", ext: new { grade = "a", colors = Strings("red", "blue") });
        await CreateAsync(client, "M-2", ext: new { grade = "b", colors = Strings("black") });
        await CreateAsync(client, "M-3", ext: new { colors = Array.Empty<string>() });

        (await FilterAsync(client, "ext.grade", "eq", "a")).ShouldBe(["M-1"]);
        (await FilterAsync(client, "ext.grade", "ne", "a")).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.grade", "in", Strings("a", "b"))).ShouldBe(["M-1", "M-2"]);
        (await FilterAsync(client, "ext.grade", "notIn", Strings("a"))).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.grade", "isEmpty", null)).ShouldBe(["M-3"]);

        (await FilterAsync(client, "ext.colors", "contains", "blue")).ShouldBe(["M-1"]);
        (await FilterAsync(client, "ext.colors", "in", Strings("blue", "black"))).ShouldBe(["M-1", "M-2"]);
        (await FilterAsync(client, "ext.colors", "notIn", Strings("red"))).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.colors", "isEmpty", null)).ShouldBe(["M-3"]);
        (await FilterAsync(client, "ext.colors", "isNotEmpty", null)).ShouldBe(["M-1", "M-2"]);
    }

    [Fact]
    public async Task Query_InjectionLikeValues_AreTreatedAsData()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "note", type = "text", name = "说明", filterable = true });
        await CreateAsync(client, "M-1", ext: new { note = "plain" });
        await CreateAsync(client, "M-2", ext: new { note = "x' OR '1'='1" });

        (await FilterAsync(client, "code", "eq", "M-1' OR '1'='1")).ShouldBeEmpty();
        (await FilterAsync(client, "code", "contains", "'; DROP TABLE basedata.material; --")).ShouldBeEmpty();
        (await FilterAsync(client, "ext.note", "eq", "x' OR '1'='1")).ShouldBe(["M-2"]);
        (await FilterAsync(client, "ext.note", "contains", "' OR '")).ShouldBe(["M-2"]);

        // 表仍在、数据完好
        Codes(await QueryAsync(client, new { })).ShouldBe(["M-1", "M-2"]);
    }

    [Fact]
    public async Task Query_OutsideWhitelist_ReturnsRequestInvalid()
    {
        using var client = fixture.CreateClient();
        await CreateFieldAsync(client, new { code = "hidden_note", type = "text", name = "不可筛选", filterable = false });
        await CreateFieldAsync(client, new { code = "colors", type = "multiSelect", name = "颜色", filterable = true, options = Options("red") });

        object[] invalid =
        [
            new { filters = new[] { Filter("nothing", "eq", "x") } },
            new { filters = new[] { Filter("ext.hidden_note", "eq", "x") } },
            new { filters = new[] { Filter("tenant_id", "eq", "x") } },
            new { filters = new[] { Filter("code", "gt", "x") } },
            new { filters = new[] { Filter("code", "eq", 1) } },
            new { filters = new[] { Filter("code", "in", Array.Empty<string>()) } },
            new { filters = new[] { Filter("ext.colors", "contains", "green") } },
            new { sort = new[] { new { field = "ext.colors", direction = "asc" } } },
            new { sort = new[] { new { field = "code; DROP TABLE x", direction = "asc" } } },
            new { pageSize = 201 },
            new { page = 0 },
        ];

        foreach (var body in invalid)
        {
            using var response = await client.PostAsJsonAsync(Query, body, CancellationToken);
            await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.request.invalid");
        }
    }

    [Fact]
    public async Task Query_ReturnsOnlyActiveCustomFieldsAndOwnTenantRows()
    {
        using var owner = fixture.CreateClient();
        await CreateFieldAsync(owner, new { code = "old_no", type = "text", name = "旧编号" });
        await CreateFieldAsync(owner, new { code = "new_no", type = "text", name = "新编号" });
        await CreateAsync(owner, "M-1", ext: new { old_no = "O1", new_no = "N1" });
        (await owner.DeleteAsync(new Uri($"{Fields}/ext.old_no", UriKind.Relative), CancellationToken)).EnsureSuccessStatusCode();

        var result = await QueryAsync(owner, new { });
        result["items"]![0]!["values"]!["ext"]!.ToJsonString().ShouldBe("""{"new_no":"N1"}""");

        using var other = fixture.CreateClient();
        await CreateAsync(other, "M-OTHER");
        Codes(await QueryAsync(other, new { })).ShouldBe(["M-OTHER"]);
    }

    [Fact]
    public async Task Query_WithoutTenant_ReturnsSessionExpired()
    {
        using var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Remove(Platform.Testing.TestAuthHandler.TenantHeader);

        using var response = await client.PostAsJsonAsync(Query, new { }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
    }

    private static string[] Strings(params string[] values) => values;

    private static object?[] Range(object? from, object? to) => [from, to];

    private static object Filter(string field, string op, object? value) => new { field, @operator = op, value };

    private static object[] Options(params string[] values) => [.. values.Select(value => new { value, label = value })];

    /// <summary>筛选结果的编码，按序号排序（不依赖数据库排序规则）。</summary>
    private static async Task<List<string>> FilterAsync(HttpClient client, string field, string op, object? value) =>
        [.. Codes(await QueryAsync(client, new { filters = new[] { Filter(field, op, value) } })).Order(StringComparer.Ordinal)];

    private static async Task<JsonObject> QueryAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync(Query, body, CancellationToken);
        var text = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return JsonNode.Parse(text).ShouldBeOfType<JsonObject>();
    }

    private static List<string> Codes(JsonObject result) =>
        [.. result["items"]!.AsArray().Select(item => item!["values"]!["code"]!.GetValue<string>())];

    private static async Task CreateAsync(HttpClient client, string code, string? name = null, object? ext = null)
    {
        using var response = await client.PostAsJsonAsync(
            Materials, new { values = new { code, name = name ?? "物料-" + code, materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, CancellationToken), ext = ext ?? new { } } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task CreateFieldAsync(HttpClient client, object field)
    {
        using var response = await client.PostAsJsonAsync(Fields, field, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }
}
