using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>部门接口（F-B07，BE-101）：树形、上级、禁止循环、有下级不可删。每个用例用新租户。</summary>
public class DepartmentApiTests(BaseDataHostFixture fixture)
{
    private const string Departments = "/api/basedata/departments";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsDepartment()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "D-01", "机加车间");

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Departments}/{created["id"]}", CancellationToken);
        JsonNode.DeepEquals(fetched!["values"], JsonNode.Parse("""{"code":"D-01","name":"机加车间","parentId":null,"leaderUserId":null,"status":"active","ext":{}}""")).ShouldBeTrue(fetched.ToJsonString());
        fetched["version"]!.GetValue<long>().ShouldBe(created["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Create_MissingFields_ReturnsRequiredErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = " ", name = (string?)null } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["code:validation.required", "name:validation.required"]);
    }

    [Fact]
    public async Task Create_DuplicatedCode_Returns422()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "D-DUP", "A");

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-DUP", name = "B" } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    [Fact]
    public async Task Create_ParentNotFound_ReturnsReferenceInvalid()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-1", name = "A", parentId = Guid.CreateVersion7() } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["parentId:validation.reference_invalid"]);
    }

    [Fact]
    public async Task Create_LeaderNotFound_ReturnsReferenceInvalid()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-1", name = "A", leaderUserId = Guid.CreateVersion7() } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["leaderUserId:validation.reference_invalid"]);
    }

    [Fact]
    public async Task Create_UnderDisabledParent_ReturnsRecordDisabled()
    {
        using var client = fixture.CreateClient();
        var parent = await CreateAsync(client, "D-P", "停用的上级", isEnabled: false);

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-C", name = "下级", parentId = parent["id"] } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
        problem["args"]!["name"]!.GetValue<string>().ShouldBe("停用的上级");
    }

    [Fact]
    public async Task List_ReturnsAllDepartmentsOrderedByCode()
    {
        using var client = fixture.CreateClient();
        var root = await CreateAsync(client, "D-2", "总部");
        await CreateAsync(client, "D-1", "机加", parentId: root["id"]!.GetValue<Guid>());

        var list = await client.GetFromJsonAsync<JsonObject>(Departments, CancellationToken);

        var items = list!["items"]!.AsArray();
        items.Select(item => item!["code"]!.GetValue<string>()).ShouldBe(["D-1", "D-2"]);
        items[0]!["parentId"]!.GetValue<Guid>().ShouldBe(root["id"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task Query_ReturnsFlatRowsWithParent_AndLookupOnlyEnabled()
    {
        using var client = fixture.CreateClient();
        var root = await CreateAsync(client, "D-R", "总部");
        await CreateAsync(client, "D-C", "机加", parentId: root["id"]!.GetValue<Guid>());
        await CreateAsync(client, "D-X", "停用部门", isEnabled: false);

        using var response = await client.PostAsJsonAsync(Departments + "/query", new { pageSize = 100 }, CancellationToken);
        response.EnsureSuccessStatusCode();
        var rows = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["items"]!.AsArray();

        rows.Count.ShouldBe(3);
        rows.Single(row => row!["values"]!["code"]!.GetValue<string>() == "D-C")!["values"]!["parentId"]!.GetValue<Guid>().ShouldBe(root["id"]!.GetValue<Guid>());
        var lookup = await client.GetFromJsonAsync<JsonObject>(Departments + "/lookup", CancellationToken);
        lookup!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["总部", "机加"], ignoreOrder: true);
    }

    [Fact]
    public async Task Leader_MustExist_AndNewlySelectedMustBeEnabled()
    {
        using var client = fixture.CreateClient();
        var enabled = await CreateUserAsync(client, "lead-on", isEnabled: true);
        var disabled = await CreateUserAsync(client, "lead-off", isEnabled: false);

        using var rejected = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-1", name = "机加", leaderUserId = disabled } }, CancellationToken);
        var problem = await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
        problem["args"]!["name"]!.GetValue<string>().ShouldBe("lead-off");

        using var created = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-2", name = "机加", leaderUserId = enabled } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var record = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        record["values"]!["leaderUserId"]!.GetValue<Guid>().ShouldBe(enabled);
        record["display"]!["leaderUserId"]!.GetValue<string>().ShouldBe("lead-on");
    }

    [Fact]
    public async Task Update_ChangesNameParentAndStatus()
    {
        using var client = fixture.CreateClient();
        var a = await CreateAsync(client, "D-A", "A");
        var b = await CreateAsync(client, "D-B", "B");

        var updated = await UpdateAsync(client, b, name: "B2", parentId: a["id"]!.GetValue<Guid>(), isEnabled: false);

        updated["values"]!["name"]!.GetValue<string>().ShouldBe("B2");
        updated["values"]!["parentId"]!.GetValue<Guid>().ShouldBe(a["id"]!.GetValue<Guid>());
        updated["values"]!["status"]!.GetValue<string>().ShouldBe("disabled");
        updated["version"]!.GetValue<long>().ShouldNotBe(b["version"]!.GetValue<long>());
    }

    [Fact]
    public async Task Update_CodeChange_IsRejected()
    {
        using var client = fixture.CreateClient();
        var department = await CreateAsync(client, "D-LOCK", "A");

        using var response = await PutAsync(client, department, code: "D-NEW", name: "A");

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
    }

    [Fact]
    public async Task Update_StaleVersion_Returns409()
    {
        using var client = fixture.CreateClient();
        var department = await CreateAsync(client, "D-V", "A");
        await UpdateAsync(client, department, name: "A2");

        using var response = await PutAsync(client, department, name: "A3"); // 仍带旧版本

        await ReadProblemAsync(response, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Update_MissingVersion_ReturnsRequired()
    {
        using var client = fixture.CreateClient();
        var department = await CreateAsync(client, "D-NV", "A");

        using var response = await client.PutAsJsonAsync($"{Departments}/{department["id"]}", new { values = new { name = "A2" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["version:validation.required"]);
    }

    [Fact]
    public async Task Update_ParentToSelf_IsCircular()
    {
        using var client = fixture.CreateClient();
        var department = await CreateAsync(client, "D-S", "A");

        using var response = await PutAsync(client, department, name: "A", parentId: department["id"]!.GetValue<Guid>());

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "basedata.department.circular_parent");
    }

    [Fact]
    public async Task Update_ParentToDescendant_IsCircular()
    {
        using var client = fixture.CreateClient();
        var root = await CreateAsync(client, "D-R", "R");
        var child = await CreateAsync(client, "D-C", "C", parentId: root["id"]!.GetValue<Guid>());
        var grandchild = await CreateAsync(client, "D-G", "G", parentId: child["id"]!.GetValue<Guid>());

        using var response = await PutAsync(client, root, name: "R", parentId: grandchild["id"]!.GetValue<Guid>());

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "basedata.department.circular_parent");
    }

    [Fact]
    public async Task Update_DisabledParentUnchanged_IsAllowed()
    {
        // 上级后来被停用，不影响下级继续修改其他内容（只有「新选」停用的上级才被拒绝）
        using var client = fixture.CreateClient();
        var parent = await CreateAsync(client, "D-P", "P");
        var child = await CreateAsync(client, "D-C", "C", parentId: parent["id"]!.GetValue<Guid>());
        await UpdateAsync(client, parent, name: "P", isEnabled: false);

        var updated = await UpdateAsync(client, child, name: "C2", parentId: parent["id"]!.GetValue<Guid>());

        updated["values"]!["name"]!.GetValue<string>().ShouldBe("C2");
    }

    [Fact]
    public async Task Delete_WithChildren_IsRejected_ThenAllowedAfterChildrenRemoved()
    {
        using var client = fixture.CreateClient();
        var parent = await CreateAsync(client, "D-P", "P");
        var child = await CreateAsync(client, "D-C", "C", parentId: parent["id"]!.GetValue<Guid>());

        using var rejected = await client.DeleteAsync($"{Departments}/{parent["id"]}", CancellationToken);
        await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "basedata.department.has_children");

        using var deletedChild = await client.DeleteAsync($"{Departments}/{child["id"]}", CancellationToken);
        deletedChild.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var deletedParent = await client.DeleteAsync($"{Departments}/{parent["id"]}", CancellationToken);
        deletedParent.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var gone = await client.GetAsync($"{Departments}/{parent["id"]}", CancellationToken);
        gone.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_Unknown_Returns404()
    {
        using var client = fixture.CreateClient();

        using var response = await client.DeleteAsync($"{Departments}/{Guid.CreateVersion7()}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConcurrentOppositeMoves_NeverFormACycle()
    {
        // A、B 并发互相设为对方的下级：加锁串行后，必有一个被判定为循环
        using var client = fixture.CreateClient();
        var a = await CreateAsync(client, "D-A", "A");
        var b = await CreateAsync(client, "D-B", "B");

        var responses = await Task.WhenAll(
            PutAsync(client, a, name: "A", parentId: b["id"]!.GetValue<Guid>()),
            PutAsync(client, b, name: "B", parentId: a["id"]!.GetValue<Guid>()));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.UnprocessableEntity).ShouldBe(1);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name, Guid? parentId = null, bool isEnabled = true)
    {
        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code, name, parentId, status = isEnabled ? "active" : "disabled" } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken)).ShouldNotBeNull();
    }

    private static Task<HttpResponseMessage> PutAsync(
        HttpClient client, JsonObject department, string? name = null, string? code = null, Guid? parentId = null, bool isEnabled = true) =>
        client.PutAsJsonAsync(
            $"{Departments}/{department["id"]}",
            new { values = new { code = code ?? department["values"]!["code"]!.GetValue<string>(), name = name ?? Name(department), parentId, status = isEnabled ? "active" : "disabled" }, version = department["version"]!.GetValue<long>() },
            CancellationToken);

    private static async Task<JsonObject> UpdateAsync(HttpClient client, JsonObject department, string? name = null, Guid? parentId = null, bool isEnabled = true)
    {
        using var response = await PutAsync(client, department, name, parentId: parentId, isEnabled: isEnabled);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken)).ShouldNotBeNull();
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, bool isEnabled)
    {
        var phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var response = await client.PostAsJsonAsync("/api/basedata/users", new { values = new { account, name = account, phone, departmentIds = Array.Empty<Guid>(), status = isEnabled ? "active" : "disabled" } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static string Name(JsonObject department) => department["values"]!["name"]!.GetValue<string>();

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
