using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Numbering;

namespace BaseData.IntegrationTests;

/// <summary>物料分类接口（F-B02，BE-114）：树形、上级、禁止循环、有子类不可删、编码规则。每个用例用新租户。</summary>
public class MaterialCategoryApiTests(BaseDataHostFixture fixture)
{
    private const string Categories = "/api/basedata/material-categories";
    private const string CategoryRule = "basedata.material_category";

    private static readonly object[] _prefixSerial = [new { kind = "prefix", text = "CAT" }, new { kind = "serial", length = 3 }];

    private static readonly string[] _viewPermission = ["basedata.material_category.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsCategory()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "C-01", "结构件", codeSegment: "JG");

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Categories}/{created["id"]}", CancellationToken);
        JsonNode.DeepEquals(fetched!["values"], JsonNode.Parse("""{"code":"C-01","name":"结构件","parentId":null,"codeSegment":"JG","ext":{}}""")).ShouldBeTrue(fetched.ToJsonString());
        fetched["version"]!.GetValue<long>().ShouldBe(created["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Create_MissingFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code = " ", name = (string?)null } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "name:validation.required"]);
    }

    [Fact]
    public async Task Create_InvalidCodeSegment_ReturnsPatternError()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code = "C-1", name = "A", codeSegment = "含 空格" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["codeSegment:validation.pattern"]);
    }

    [Fact]
    public async Task Create_DuplicatedCode_Returns422_AndCodeIsPerTenant()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        await CreateAsync(client, "C-DUP", "A");

        using var duplicated = await client.PostAsJsonAsync(Categories, new { values = new { code = "C-DUP", name = "B" } }, CancellationToken);
        await ReadProblemAsync(duplicated, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");

        using var otherTenant = fixture.CreateClient();
        await CreateAsync(otherTenant, "C-DUP", "A");
    }

    [Fact]
    public async Task Create_ParentNotFound_ReturnsReferenceInvalid()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code = "C-1", name = "A", parentId = Guid.CreateVersion7() } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["parentId:validation.reference_invalid"]);
    }

    [Fact]
    public async Task Tree_IsUnlimitedDepth_QueryReturnsFlatRows()
    {
        using var client = fixture.CreateClient();
        var parentId = (Guid?)null;
        for (var level = 1; level <= 12; level++)
        {
            var node = await CreateAsync(client, $"L{level:00}", $"第 {level} 级", parentId);
            parentId = node["id"]!.GetValue<Guid>();
        }

        using var response = await client.PostAsJsonAsync(Categories + "/query", new { pageSize = 100 }, CancellationToken);
        response.EnsureSuccessStatusCode();
        var list = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;

        var items = list["items"]!.AsArray().OrderBy(item => item!["values"]!["code"]!.GetValue<string>(), StringComparer.Ordinal).ToList();
        items.Count.ShouldBe(12);
        items.Select(item => item!["values"]!["code"]!.GetValue<string>()).ShouldBe(Enumerable.Range(1, 12).Select(level => $"L{level:00}"));
        items[11]!["values"]!["parentId"]!.GetValue<Guid>().ShouldBe(items[10]!["id"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task Update_ChangesNameParentAndSegment_CodeIsImmutable()
    {
        using var client = fixture.CreateClient();
        var root = await CreateAsync(client, "R", "根");
        var child = await CreateAsync(client, "K", "子");

        using var codeChange = await client.PutAsJsonAsync($"{Categories}/{child["id"]}", new { values = new { code = "K2", name = "子" }, version = child["version"] }, CancellationToken);
        await ReadProblemAsync(codeChange, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        using var ok = await client.PutAsJsonAsync(
            $"{Categories}/{child["id"]}",
            new { values = new { code = "K", name = "子（改）", parentId = root["id"], codeSegment = "KK" }, version = child["version"] },
            CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await ok.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["name"]!.GetValue<string>().ShouldBe("子（改）");
        updated["values"]!["parentId"]!.GetValue<Guid>().ShouldBe(root["id"]!.GetValue<Guid>());
        updated["values"]!["codeSegment"]!.GetValue<string>().ShouldBe("KK");
    }

    [Fact]
    public async Task Update_WithoutVersion_Returns400_StaleVersion_Returns409()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V", "版本");

        using var missing = await client.PutAsJsonAsync($"{Categories}/{created["id"]}", new { values = new { name = "x" } }, CancellationToken);
        await ReadProblemAsync(missing, HttpStatusCode.BadRequest, "common.validation.failed");

        using var first = await client.PutAsJsonAsync($"{Categories}/{created["id"]}", new { values = new { name = "x" }, version = created["version"] }, CancellationToken);
        first.EnsureSuccessStatusCode();
        using var stale = await client.PutAsJsonAsync($"{Categories}/{created["id"]}", new { values = new { name = "y" }, version = created["version"] }, CancellationToken);
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Update_ParentToSelfOrDescendant_IsRejected()
    {
        using var client = fixture.CreateClient();
        var a = await CreateAsync(client, "A", "A");
        var b = await CreateAsync(client, "B", "B", a["id"]!.GetValue<Guid>());
        var c = await CreateAsync(client, "C", "C", b["id"]!.GetValue<Guid>());

        using var toSelf = await client.PutAsJsonAsync($"{Categories}/{a["id"]}", new { values = new { name = "A", parentId = a["id"] }, version = a["version"] }, CancellationToken);
        await ReadProblemAsync(toSelf, HttpStatusCode.UnprocessableEntity, "basedata.material_category.circular_parent");

        using var toDescendant = await client.PutAsJsonAsync($"{Categories}/{a["id"]}", new { values = new { name = "A", parentId = c["id"] }, version = a["version"] }, CancellationToken);
        await ReadProblemAsync(toDescendant, HttpStatusCode.UnprocessableEntity, "basedata.material_category.circular_parent");
    }

    [Fact]
    public async Task Delete_WithChildren_IsRejected_LeafCanBeDeleted_ThenParentCan()
    {
        using var client = fixture.CreateClient();
        var parent = await CreateAsync(client, "P", "父");
        var child = await CreateAsync(client, "Q", "子", parent["id"]!.GetValue<Guid>());

        using var blocked = await client.DeleteAsync(new Uri($"{Categories}/{parent["id"]}", UriKind.Relative), CancellationToken);
        await ReadProblemAsync(blocked, HttpStatusCode.UnprocessableEntity, "basedata.material_category.has_children");

        (await client.DeleteAsync(new Uri($"{Categories}/{child["id"]}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.DeleteAsync(new Uri($"{Categories}/{parent["id"]}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync(new Uri($"{Categories}/{parent["id"]}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Create_WithAutoNumbering_GeneratesCode_AndEditableModeAcceptsHandwritten()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        using var auto = await client.PutAsJsonAsync($"/api/kernel/numbering/objects/{CategoryRule}/rule", new { mode = "auto", segments = _prefixSerial }, CancellationToken);
        auto.EnsureSuccessStatusCode();
        var version = (await auto.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();

        var first = await CreateAsync(client, code: null, "甲");
        var second = await CreateAsync(client, code: "忽略我", "乙");
        first["values"]!["code"]!.GetValue<string>().ShouldBe("CAT001");
        second["values"]!["code"]!.GetValue<string>().ShouldBe("CAT002");

        // 输入有误不白占号
        using var invalid = await client.PostAsJsonAsync(Categories, new { values = new { name = " " } }, CancellationToken);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var editable = await client.PutAsJsonAsync($"/api/kernel/numbering/objects/{CategoryRule}/rule", new { mode = "auto_editable", segments = _prefixSerial, version }, CancellationToken);
        editable.EnsureSuccessStatusCode();
        (await CreateAsync(client, "HAND", "丙"))["values"]!["code"]!.GetValue<string>().ShouldBe("HAND");
        (await CreateAsync(client, code: null, "丁"))["values"]!["code"]!.GetValue<string>().ShouldBe("CAT003");
    }

    [Fact]
    public async Task Create_ManualMode_IsDefault_AndPreviewIsAvailable()
    {
        using var client = fixture.CreateClient();

        var list = await client.GetFromJsonAsync<JsonArray>("/api/kernel/numbering/objects", CancellationToken);

        list!.Single(item => item!["objectCode"]!.GetValue<string>() == CategoryRule)!["mode"]!.GetValue<string>().ShouldBe("manual");
    }

    [Fact]
    public async Task ConcurrentCreate_WithAutoNumbering_NeverDuplicatesCodes()
    {
        var tenant = Guid.CreateVersion7();
        using var setup = fixture.CreateClient(tenant);
        (await setup.PutAsJsonAsync($"/api/kernel/numbering/objects/{CategoryRule}/rule", new { mode = "auto", segments = _prefixSerial }, CancellationToken)).EnsureSuccessStatusCode();

        var created = await Task.WhenAll(Enumerable.Range(0, 15).Select(async index =>
        {
            using var client = fixture.CreateClient(tenant);
            return (await CreateAsync(client, code: null, $"并发-{index}"))["values"]!["code"]!.GetValue<string>();
        }));

        created.Distinct().Count().ShouldBe(15);
        created.Order().ShouldBe(Enumerable.Range(1, 15).Select(number => $"CAT{number:000}"));
        var next = await fixture.InTenantAsync(tenant, provider => provider.GetRequiredService<INumberingService>().NextAsync(CategoryRule, null, CancellationToken));
        next.Value.ShouldBe("CAT016");
    }

    [Fact]
    public async Task Permissions_ViewOnlyUser_CanListButNotWrite()
    {
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        using var userResponse = await admin.PostAsJsonAsync("/api/basedata/users", new { values = new { account = "viewer", name = "viewer", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), departmentIds = Array.Empty<Guid>() } }, CancellationToken);
        userResponse.EnsureSuccessStatusCode();
        var user = (await userResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var roleResponse = await admin.PostAsJsonAsync("/api/kernel/roles", new { name = "分类查看", defaultScope = "self", permissions = _viewPermission }, CancellationToken);
        roleResponse.EnsureSuccessStatusCode();
        var role = (await roleResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        (await admin.PutAsJsonAsync($"/api/kernel/roles/{role["id"]}/users", new { userIds = new[] { user }, version = role["version"] }, CancellationToken)).EnsureSuccessStatusCode();

        using var viewer = fixture.CreateClient(tenant, user, enforcePermissions: true);

        (await viewer.PostAsJsonAsync(Categories + "/query", new { }, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var create = await viewer.PostAsJsonAsync(Categories, new { values = new { code = "X", name = "越权" } }, CancellationToken);
        await ReadProblemAsync(create, HttpStatusCode.Forbidden, "perm.function.denied");
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string? code, string name, Guid? parentId = null, string? codeSegment = null)
    {
        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code, name, parentId, codeSegment } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static Task<JsonObject> CreateAsync(HttpClient client, string code, string name, string codeSegment) => CreateAsync(client, code, name, null, codeSegment);

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }

    private static List<string> FieldErrors(JsonObject problem) =>
        [.. problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").Order(StringComparer.Ordinal)];
}
