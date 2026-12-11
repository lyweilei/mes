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

        created["scale"]!.GetValue<int>().ShouldBe(3);
        created["rounding"]!.GetValue<string>().ShouldBe("half_up");
        created["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Units}/{created["id"]}", CancellationToken);
        fetched!["code"]!.GetValue<string>().ShouldBe("KG");
        fetched["version"]!.GetValue<long>().ShouldBe(created["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Create_InvalidScaleAndRounding_ReturnFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Units, new { code = "X", name = "x", scale = 7, rounding = "round" }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["rounding:validation.option_invalid", "scale:validation.max"]);
    }

    [Fact]
    public async Task Create_MissingFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Units, new { code = " " }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "name:validation.required", "rounding:validation.required", "scale:validation.required"]);
    }

    [Fact]
    public async Task Create_DuplicatedCode_Returns422_ButOtherTenantMayReuseIt()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "DUP", "A", 0, "up");

        using var duplicated = await client.PostAsJsonAsync(Units, new { code = "DUP", name = "B", scale = 0, rounding = "up" }, CancellationToken);
        await ReadProblemAsync(duplicated, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");

        using var other = fixture.CreateClient();
        await CreateAsync(other, "DUP", "A", 0, "up");
    }

    [Fact]
    public async Task Update_ChangesRule_CodeIsImmutable_VersionRequired()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M", "米", 2, "half_up");

        using var codeChange = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { code = "M2", name = "米", scale = 2, rounding = "half_up", version = created["version"] }, CancellationToken);
        await ReadProblemAsync(codeChange, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        using var noVersion = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { name = "米", scale = 2, rounding = "half_up" }, CancellationToken);
        await ReadProblemAsync(noVersion, HttpStatusCode.BadRequest, "common.validation.failed");

        using var ok = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { code = "M", name = "公尺", scale = 4, rounding = "down", isEnabled = false, version = created["version"] }, CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await ok.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["scale"]!.GetValue<int>().ShouldBe(4);
        updated["rounding"]!.GetValue<string>().ShouldBe("down");
        updated["isEnabled"]!.GetValue<bool>().ShouldBeFalse();

        using var stale = await client.PutAsJsonAsync($"{Units}/{created["id"]}", new { name = "x", scale = 1, rounding = "up", version = created["version"] }, CancellationToken);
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

        var first = (await client.GetFromJsonAsync<JsonObject>(Units, CancellationToken))!["items"]!.AsArray();
        first.Select(item => item!["name"]!.GetValue<string>()).ShouldBe(["吨", "毫米", "克", "件", "千克", "升", "米", "箱", "个", "套"], ignoreOrder: true);
        var kg = first.Single(item => item!["code"]!.GetValue<string>() == "KG")!;
        kg["scale"]!.GetValue<int>().ShouldBe(3);
        kg["rounding"]!.GetValue<string>().ShouldBe("half_up");

        using var edit = await client.PutAsJsonAsync($"{Units}/{kg["id"]}", new { name = "公斤", scale = 1, rounding = "up", version = kg["version"] }, CancellationToken);
        edit.EnsureSuccessStatusCode();
        await fixture.ProvisionTenantAsync(tenant, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);

        var second = (await client.GetFromJsonAsync<JsonObject>(Units, CancellationToken))!["items"]!.AsArray();
        second.Count.ShouldBe(10);
        second.Single(item => item!["code"]!.GetValue<string>() == "KG")!["name"]!.GetValue<string>().ShouldBe("公斤");
    }

    [Fact]
    public async Task Permissions_ViewOnlyUser_CanListButNotWrite()
    {
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        using var userResponse = await admin.PostAsJsonAsync("/api/basedata/users", new { account = "viewer", name = "viewer", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), departmentIds = Array.Empty<Guid>() }, CancellationToken);
        userResponse.EnsureSuccessStatusCode();
        var user = (await userResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var roleResponse = await admin.PostAsJsonAsync("/api/kernel/roles", new { name = "单位查看", defaultScope = "self", permissions = _viewPermission }, CancellationToken);
        roleResponse.EnsureSuccessStatusCode();
        var role = (await roleResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        (await admin.PutAsJsonAsync($"/api/kernel/roles/{role["id"]}/users", new { userIds = new[] { user }, version = role["version"] }, CancellationToken)).EnsureSuccessStatusCode();
        using var viewer = fixture.CreateClient(tenant, user, enforcePermissions: true);

        (await viewer.GetAsync(new Uri(Units, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var create = await viewer.PostAsJsonAsync(Units, new { code = "X", name = "x", scale = 0, rounding = "up" }, CancellationToken);
        await ReadProblemAsync(create, HttpStatusCode.Forbidden, "perm.function.denied");
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name, int scale, string rounding)
    {
        using var response = await client.PostAsJsonAsync(Units, new { code, name, scale, rounding }, CancellationToken);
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

    private static List<string> FieldErrors(JsonObject problem) =>
        [.. problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").Order(StringComparer.Ordinal)];
}
