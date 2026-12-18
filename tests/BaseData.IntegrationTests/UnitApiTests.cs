using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>计量单位接口（F-B01，BE-113）：增删改查、精度与取舍规则校验、开通租户预置常用单位、权限。每个用例用新租户。</summary>
public class UnitApiTests(BaseDataHostFixture fixture)
{
    private const string Units = "/api/basedata/units";

    private static readonly string[] _viewPermission = ["basedata.unit.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsUnit()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "KG", "千克", 3, "half_up");

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Units}/{created["id"]}", CancellationToken);
        JsonNode.DeepEquals(fetched!["values"], JsonNode.Parse("""{"code":"KG","name":"千克","scale":3,"rounding":"half_up","status":"active","ext":{}}""")).ShouldBeTrue(fetched.ToJsonString());
        fetched["version"]!.GetValue<long>().ShouldBe(created["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Create_InvalidScaleAndRounding_ReturnFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Units, new { values = new { code = "X", name = "x", scale = 7, rounding = "round" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["rounding:validation.option_invalid", "scale:validation.max"]);
    }

    [Theory]
    [InlineData("\"2\"")]
    [InlineData("1.5")]
    public async Task Create_NonIntegerScale_ReturnsRequestInvalid(string scale)
    {
        using var client = fixture.CreateClient();
        using var content = new StringContent("{\"values\":{\"code\":\"S\",\"name\":\"s\",\"scale\":" + scale + ",\"rounding\":\"up\"}}", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(new Uri(Units, UriKind.Relative), content, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.request.invalid");
    }

    [Fact]
    public async Task Create_MissingFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Units, new { values = new { code = " " } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "name:validation.required", "rounding:validation.required", "scale:validation.required"]);
    }

    [Fact]
    public async Task Create_DuplicatedCode_Returns422_ButOtherTenantMayReuseIt()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "DUP", "A", 0, "up");

        using var duplicated = await client.PostAsJsonAsync(Units, new { values = new { code = "DUP", name = "B", scale = 0, rounding = "up" } }, CancellationToken);
        await ReadProblemAsync(duplicated, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");

        using var other = fixture.CreateClient();
        await CreateAsync(other, "DUP", "A", 0, "up");
    }

    [Fact]
    public async Task Update_ChangesRule_CodeIsImmutable_VersionRequired()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M", "米", 2, "half_up");

        using var codeChange = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { version = created["version"], values = new { code = "M2", name = "米", scale = 2, rounding = "half_up" } }, CancellationToken);
        await ReadProblemAsync(codeChange, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        using var noVersion = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { values = new { name = "米", scale = 2, rounding = "half_up" } }, CancellationToken);
        await ReadProblemAsync(noVersion, HttpStatusCode.BadRequest, "common.validation.failed");

        using var ok = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { version = created["version"], values = new { code = "M", name = "公尺", scale = 4, rounding = "down", status = "disabled" } }, CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await ok.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["scale"]!.GetValue<int>().ShouldBe(4);
        updated["values"]!["rounding"]!.GetValue<string>().ShouldBe("down");
        updated["values"]!["status"]!.GetValue<string>().ShouldBe("disabled");

        using var stale = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { version = created["version"], values = new { name = "x", scale = 1, rounding = "up" } }, CancellationToken);
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Delete_RemovesUnit_AndUnknownReturns404()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "DEL", "删", 0, "half_up");

        (await client.DeleteAsync(new Uri($"{Units}/{created["id"]}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync(new Uri($"{Units}/{created["id"]}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.DeleteAsync(new Uri($"{Units}/{Guid.CreateVersion7()}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ProvisionTenant_SeedsCommonUnits_Idempotently_AndKeepsTenantEdits()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenant, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        using var client = fixture.CreateClient(tenant);

        var first = await QueryAllAsync(client);
        first.Select(item => item["values"]!["name"]!.GetValue<string>()).ShouldBe(["吨", "毫米", "克", "件", "千克", "升", "米", "箱", "个", "套"], ignoreOrder: true);
        var kg = first.Single(item => item["values"]!["code"]!.GetValue<string>() == "KG");
        kg["values"]!["scale"]!.GetValue<int>().ShouldBe(3);
        kg["values"]!["rounding"]!.GetValue<string>().ShouldBe("half_up");

        var kgRecord = await client.GetFromJsonAsync<JsonObject>($"{Units}/{kg["id"]}", CancellationToken);
        using var edit = await client.PutAsJsonAsync($"{Units}/{kg["id"]}", new { version = kgRecord!["version"], values = new { code = "KG", name = "公斤", scale = 1, rounding = "up" } }, CancellationToken);
        edit.StatusCode.ShouldBe(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync(CancellationToken));
        await fixture.ProvisionTenantAsync(tenant, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);

        var second = await QueryAllAsync(client);
        second.Count.ShouldBe(10);
        second.Single(item => item["values"]!["code"]!.GetValue<string>() == "KG")["values"]!["name"]!.GetValue<string>().ShouldBe("公斤");
    }

    [Fact]
    public async Task Permissions_ViewOnlyUser_CanListButNotWrite()
    {
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        using var userResponse = await admin.PostAsJsonAsync("/api/basedata/users", new { values = new { account = "viewer", name = "viewer", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), departmentIds = Array.Empty<Guid>() } }, CancellationToken);
        userResponse.EnsureSuccessStatusCode();
        var user = (await userResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var roleResponse = await admin.PostAsJsonAsync("/api/kernel/roles", new { name = "单位查看", defaultScope = "self", permissions = _viewPermission }, CancellationToken);
        roleResponse.EnsureSuccessStatusCode();
        var role = (await roleResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        (await admin.PutAsJsonAsync($"/api/kernel/roles/{role["id"]}/users", new { userIds = new[] { user }, version = role["version"] }, CancellationToken)).EnsureSuccessStatusCode();
        using var viewer = fixture.CreateClient(tenant, user, enforcePermissions: true);

        using var query = await viewer.PostAsJsonAsync(Units + "/query", new { }, CancellationToken);
        query.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var create = await viewer.PostAsJsonAsync(Units, new { values = new { code = "X", name = "x", scale = 0, rounding = "up" } }, CancellationToken);
        await ReadProblemAsync(create, HttpStatusCode.Forbidden, "perm.function.denied");
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name, int scale, string rounding)
    {
        using var response = await client.PostAsJsonAsync(Units, new { values = new { code, name, scale, rounding } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<List<JsonObject>> QueryAllAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(Units + "/query", new { pageSize = 100 }, CancellationToken);
        response.EnsureSuccessStatusCode();
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        return [.. body["items"]!.AsArray().Select(item => item!.AsObject())];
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
