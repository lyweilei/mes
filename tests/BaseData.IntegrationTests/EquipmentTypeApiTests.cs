using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>设备类型接口（F-B08，BE-305）。每个用例用新租户，互不影响。</summary>
public class EquipmentTypeApiTests(BaseDataHostFixture fixture)
{
    private const string Items = "/api/basedata/equipment-types";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsRecordAndDefaultsToActive()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "ET-001", "尺寸超差");

        var id = created["id"]!.GetValue<Guid>();
        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Items}/{id}", CancellationToken);
        JsonNode.DeepEquals(fetched!["values"], JsonNode.Parse("""{"code":"ET-001","name":"尺寸超差","status":"active","ext":{}}""")).ShouldBeTrue(fetched.ToJsonString());
    }

    [Fact]
    public async Task Create_MissingFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = " " } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "name:validation.required"]);
    }

    [Fact]
    public async Task Create_DuplicateCode_ReturnsCodeDuplicated()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "ET-DUP", "划伤");

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = "ET-DUP", name = "另一个" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
        problem["args"]!["code"]!.GetValue<string>().ShouldBe("ET-DUP");
    }

    [Fact]
    public async Task Update_ChangesNameAndStatus_ThenDisabledItemLeavesLookup()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "ET-UPD", "毛刺");
        await CreateAsync(client, "ET-KEEP", "变形");
        var id = created["id"]!.GetValue<Guid>();

        (await LookupLabelsAsync(client)).ShouldBe(["ET-KEEP 变形", "ET-UPD 毛刺"]);

        using var response = await client.PutAsJsonAsync(
            $"{Items}/{id}", new { version = created["version"]!.GetValue<long>(), values = new { code = "ET-UPD", name = "毛刺（改）", status = "disabled" } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["status"]!.GetValue<string>().ShouldBe("disabled");
        (await LookupLabelsAsync(client)).ShouldBe(["ET-KEEP 变形"], "停用后不能再被选择");
        (await client.GetFromJsonAsync<JsonObject>($"{Items}/{id}", CancellationToken))!["values"]!["name"]!.GetValue<string>().ShouldBe("毛刺（改）");
    }

    [Fact]
    public async Task Update_CodeChanged_IsRejected()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "ET-CODE", "A");

        using var response = await client.PutAsJsonAsync(
            $"{Items}/{created["id"]!.GetValue<Guid>()}", new { version = created["version"]!.GetValue<long>(), values = new { code = "ET-OTHER", name = "A" } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Update_StaleVersion_ReturnsConflict()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "ET-VER", "A");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        (await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { name = "第一次" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var response = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { name = "第二次" } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Delete_RemovesItem_ThenGetReturnsNotFound()
    {
        using var client = fixture.CreateClient();
        var id = (await CreateAsync(client, "ET-DEL", "A"))["id"]!.GetValue<Guid>();

        using var deleted = await client.DeleteAsync($"{Items}/{id}", CancellationToken);
        using var fetched = await client.GetAsync($"{Items}/{id}", CancellationToken);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        fetched.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Query_FiltersByStatus()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "ET-Q1", "A");
        var second = await CreateAsync(client, "ET-Q2", "B");
        (await client.PutAsJsonAsync($"{Items}/{second["id"]!.GetValue<Guid>()}", new { version = second["version"]!.GetValue<long>(), values = new { status = "disabled" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var response = await client.PostAsJsonAsync($"{Items}/query", new { filters = new[] { new { field = "status", @operator = "eq", value = "disabled" } } }, CancellationToken);

        var list = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        list["items"]!.AsArray().Select(row => row!["values"]!["code"]!.GetValue<string>()).ShouldBe(["ET-Q2"]);
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name)
    {
        using var response = await client.PostAsJsonAsync(Items, new { values = new { code, name } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<List<string>> LookupLabelsAsync(HttpClient client)
    {
        var lookup = await client.GetFromJsonAsync<JsonObject>($"{Items}/lookup", CancellationToken);
        return [.. lookup!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>())];
    }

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
