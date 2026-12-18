using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>设备接口（F-B08，BE-305）。每个用例用新租户，互不影响。</summary>
public class EquipmentApiTests(BaseDataHostFixture fixture)
{
    private const string Items = "/api/basedata/equipments";
    private const string Types = "/api/basedata/equipment-types";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_WithAllFields_ThenGet_ReturnsRecordWithTypeDisplay()
    {
        using var client = fixture.CreateClient();
        var type = await CreateTypeAsync(client, "T-CNC", "数控机床");
        var typeId = type["id"]!.GetValue<Guid>();

        using var response = await client.PostAsJsonAsync(
            Items,
            new { values = new { code = "E-001", name = "数控车床", model = "CK6140", typeId, purchaseDate = "2026-03-05", supplier = "某供应商", status = "repairing" } },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var created = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Items}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        var expected = JsonNode.Parse($$$"""{"code":"E-001","name":"数控车床","model":"CK6140","typeId":"{{{typeId}}}","purchaseDate":"2026-03-05","supplier":"某供应商","status":"repairing","ext":{}}""");
        JsonNode.DeepEquals(fetched!["values"], expected).ShouldBeTrue(fetched.ToJsonString());
        fetched["display"]!["typeId"]!.GetValue<string>().ShouldBe("T-CNC 数控机床");
    }

    [Fact]
    public async Task Create_MinimalFields_DefaultsToInUse()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "E-MIN", "最小设备");

        created["values"]!["status"]!.GetValue<string>().ShouldBe("in_use");
    }

    [Fact]
    public async Task Create_InvalidInput_ReturnsFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = " ", purchaseDate = "2026/03/05", status = "unknown" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => error!["field"]!.GetValue<string>()).ShouldContain("code");
        problem["errors"]!.AsArray().Select(error => error!["field"]!.GetValue<string>()).ShouldContain("name");
    }

    [Fact]
    public async Task Create_DuplicateCode_ReturnsCodeDuplicated()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "E-DUP", "A");

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = "E-DUP", name = "B" } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    [Fact]
    public async Task Create_UnknownType_IsRejected()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = "E-BAD", name = "A", typeId = Guid.CreateVersion7() } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").ShouldBe(["typeId:validation.reference_invalid"]);
    }

    [Fact]
    public async Task DisabledType_CannotBeNewlySelected_ButKeptOnExistingEquipment()
    {
        using var client = fixture.CreateClient();
        var type = await CreateTypeAsync(client, "T-OLD", "旧类型");
        var typeId = type["id"]!.GetValue<Guid>();
        var equipment = await CreateAsync(client, "E-KEEP", "A", typeId);
        (await client.PutAsJsonAsync($"{Types}/{typeId}", new { version = type["version"]!.GetValue<long>(), values = new { status = "disabled" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var rejected = await client.PostAsJsonAsync(Items, new { values = new { code = "E-NEW", name = "B", typeId } }, CancellationToken);
        using var kept = await client.PutAsJsonAsync(
            $"{Items}/{equipment["id"]!.GetValue<Guid>()}",
            new { version = equipment["version"]!.GetValue<long>(), values = new { name = "A（改）", typeId } },
            CancellationToken);

        await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
        kept.StatusCode.ShouldBe(HttpStatusCode.OK, await kept.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task EquipmentType_InUse_CannotBeDeleted_ButUnusedCan()
    {
        using var client = fixture.CreateClient();
        var used = await CreateTypeAsync(client, "T-USED", "已用");
        var unused = await CreateTypeAsync(client, "T-FREE", "未用");
        await CreateAsync(client, "E-REF", "A", used["id"]!.GetValue<Guid>());

        using var blocked = await client.DeleteAsync($"{Types}/{used["id"]!.GetValue<Guid>()}", CancellationToken);
        using var removed = await client.DeleteAsync($"{Types}/{unused["id"]!.GetValue<Guid>()}", CancellationToken);

        await ReadProblemAsync(blocked, HttpStatusCode.UnprocessableEntity, "common.record.referenced");
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Update_ChangesFields_CodeChangedIsRejected_StaleVersionConflicts()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "E-UPD", "A");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();

        using var codeChanged = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { code = "E-OTHER", name = "A" } }, CancellationToken);
        using var updated = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { name = "B", status = "scrapped", purchaseDate = "2025-12-31" } }, CancellationToken);
        using var stale = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { name = "C" } }, CancellationToken);

        codeChanged.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(CancellationToken));
        var values = (await updated.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!;
        values["status"]!.GetValue<string>().ShouldBe("scrapped");
        values["purchaseDate"]!.GetValue<string>().ShouldBe("2025-12-31");
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Delete_RemovesItem_ThenGetReturnsNotFound()
    {
        using var client = fixture.CreateClient();
        var id = (await CreateAsync(client, "E-DEL", "A"))["id"]!.GetValue<Guid>();

        using var deleted = await client.DeleteAsync($"{Items}/{id}", CancellationToken);
        using var fetched = await client.GetAsync($"{Items}/{id}", CancellationToken);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        fetched.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Query_FiltersByStatusAndShowsTypeName()
    {
        using var client = fixture.CreateClient();
        var type = await CreateTypeAsync(client, "T-Q", "检测设备");
        await CreateAsync(client, "E-Q1", "A");
        var second = await CreateAsync(client, "E-Q2", "B", type["id"]!.GetValue<Guid>());
        (await client.PutAsJsonAsync($"{Items}/{second["id"]!.GetValue<Guid>()}", new { version = second["version"]!.GetValue<long>(), values = new { status = "disabled" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var response = await client.PostAsJsonAsync($"{Items}/query", new { filters = new[] { new { field = "status", @operator = "eq", value = "disabled" } } }, CancellationToken);

        var list = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var rows = list["items"]!.AsArray();
        rows.Select(row => row!["values"]!["code"]!.GetValue<string>()).ShouldBe(["E-Q2"]);
        rows[0]!["display"]!["typeId"]!.GetValue<string>().ShouldBe("T-Q 检测设备");
    }

    private static async Task<JsonObject> CreateTypeAsync(HttpClient client, string code, string name)
    {
        using var response = await client.PostAsJsonAsync(Types, new { values = new { code, name } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name, Guid? typeId = null)
    {
        using var response = await client.PostAsJsonAsync(Items, new { values = new { code, name, typeId } }, CancellationToken);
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
