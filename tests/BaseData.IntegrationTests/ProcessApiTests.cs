using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>工序接口（F-B04，BE-209）：表头 + 报工权限、不良品项两个子表的整单保存。每个用例用新租户，互不影响。</summary>
public class ProcessApiTests(BaseDataHostFixture fixture)
{
    private const string Processes = "/api/basedata/processes";
    private const string DefectItems = "/api/basedata/defect-items";
    private const string Users = "/api/basedata/users";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_WithoutSubTables_MeansAllUsersAndNoDefectItems()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "P-001", "车削");

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Processes}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        var values = fetched!["values"]!.AsObject();
        values["code"]!.GetValue<string>().ShouldBe("P-001");
        values["processingType"]!.GetValue<string>().ShouldBe("self_made");
        values["status"]!.GetValue<string>().ShouldBe("active");
        values["reportUsers"]!.AsArray().ShouldBeEmpty();
        values["defectItems"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Create_WithSubTables_ReturnsRowsWithDisplayAndEnabledAttrs()
    {
        using var client = fixture.CreateClient();
        var userId = await CreateUserAsync(client, "u-1", "张三");
        var defectId = await CreateDefectItemAsync(client, "D-1", "尺寸超差");

        var created = await CreateAsync(client, "P-002", "铣削", reportUsers: [userId], defectItems: [defectId]);

        var values = created["values"]!.AsObject();
        var userRow = values["reportUsers"]!.AsArray().ShouldHaveSingleItem()!;
        userRow["userId"]!.GetValue<Guid>().ShouldBe(userId);
        var rowId = userRow["id"]!.GetValue<Guid>();
        created["detailDisplay"]!["reportUsers"]![rowId.ToString("D")]!["userId"]!.GetValue<string>().ShouldBe("张三");
        created["detailAttrs"]!["reportUsers"]![rowId.ToString("D")]!["userId"]!["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        values["defectItems"]!.AsArray().ShouldHaveSingleItem()!["defectItemId"]!.GetValue<Guid>().ShouldBe(defectId);
    }

    [Fact]
    public async Task Create_DuplicateOrUnknownTarget_IsRejected()
    {
        using var client = fixture.CreateClient();
        var userId = await CreateUserAsync(client, "u-1", "张三");

        using var duplicated = await PostAsync(client, "P-DUP", "车削", reportUsers: [userId, userId]);
        using var unknown = await PostAsync(client, "P-UNK", "车削", defectItems: [Guid.CreateVersion7()]);

        await ReadProblemAsync(duplicated, HttpStatusCode.BadRequest, "common.validation.failed", "reportUsers[1].userId:validation.duplicated");
        await ReadProblemAsync(unknown, HttpStatusCode.BadRequest, "common.validation.failed", "defectItems[0].defectItemId:validation.reference_invalid");
    }

    [Fact]
    public async Task Create_DisabledUserOrDefectItem_CannotBeNewlySelected()
    {
        using var client = fixture.CreateClient();
        var user = await CreateUserAsync(client, "u-off", "停用的人", isEnabled: false);
        var defect = await CreateDefectItemAsync(client, "D-off", "停用项", status: "disabled");

        using var withUser = await PostAsync(client, "P-A", "车削", reportUsers: [user]);
        using var withDefect = await PostAsync(client, "P-B", "车削", defectItems: [defect]);

        withUser.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        withDefect.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await withUser.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("common.record.disabled");
    }

    [Fact]
    public async Task Update_DiffsRowsById_AndKeepsDisabledTargetsOfExistingRows()
    {
        using var client = fixture.CreateClient();
        var a = await CreateUserAsync(client, "u-a", "甲");
        var b = await CreateUserAsync(client, "u-b", "乙");
        var created = await CreateAsync(client, "P-UPD", "车削", reportUsers: [a, b]);
        var id = created["id"]!.GetValue<Guid>();
        var rows = created["values"]!["reportUsers"]!.AsArray();
        var rowA = rows.Single(row => row!["userId"]!.GetValue<Guid>() == a)!["id"]!.GetValue<Guid>();

        // 乙被停用后，已有的行仍保留并标注已停用
        await SetUserEnabledAsync(client, b, false);
        var c = await CreateUserAsync(client, "u-c", "丙");
        using var response = await client.PutAsJsonAsync(
            $"{Processes}/{id}",
            new { version = created["version"]!.GetValue<long>(), values = new { name = "车削（改）", reportUsers = new object[] { new { id = rowA, userId = a }, new { userId = c } } } },
            CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["name"]!.GetValue<string>().ShouldBe("车削（改）");
        updated["values"]!["reportUsers"]!.AsArray().Select(row => row!["userId"]!.GetValue<Guid>()).Order().ShouldBe(new[] { a, c }.Order());
        updated["values"]!["defectItems"]!.AsArray().ShouldBeEmpty();

        // 再次提交保留未变化的行：不因目标被停用而被拒绝
        await SetUserEnabledAsync(client, a, false);
        using var again = await client.PutAsJsonAsync(
            $"{Processes}/{id}",
            new { version = updated["version"]!.GetValue<long>(), values = new { reportUsers = updated["values"]!["reportUsers"]!.DeepClone() } },
            CancellationToken);
        again.StatusCode.ShouldBe(HttpStatusCode.OK, await again.Content.ReadAsStringAsync(CancellationToken));
        var finalRecord = (await again.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var disabledRow = finalRecord["values"]!["reportUsers"]!.AsArray().Single(row => row!["userId"]!.GetValue<Guid>() == a)!["id"]!.GetValue<Guid>();
        finalRecord["detailAttrs"]!["reportUsers"]![disabledRow.ToString("D")]!["userId"]!["isEnabled"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task Update_RowReassignedToDisabledTargetOfAnotherRow_IsRejected()
    {
        using var client = fixture.CreateClient();
        var a = await CreateUserAsync(client, "u-ra", "甲");
        var b = await CreateUserAsync(client, "u-rb", "乙");
        var created = await CreateAsync(client, "P-REASSIGN", "车削", reportUsers: [a, b]);
        var rowA = created["values"]!["reportUsers"]!.AsArray().Single(row => row!["userId"]!.GetValue<Guid>() == a)!["id"]!.GetValue<Guid>();
        await SetUserEnabledAsync(client, b, false);

        // 乙所在行被删除，甲所在行改选为已停用的乙：属于改选，须拒绝
        using var response = await client.PutAsJsonAsync(
            $"{Processes}/{created["id"]!.GetValue<Guid>()}",
            new { version = created["version"]!.GetValue<long>(), values = new { reportUsers = new object[] { new { id = rowA, userId = b } } } },
            CancellationToken);

        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("common.record.disabled");
    }

    [Fact]
    public async Task Update_SubTablesOmitted_KeepsRows()
    {
        using var client = fixture.CreateClient();
        var defect = await CreateDefectItemAsync(client, "D-1", "划伤");
        var created = await CreateAsync(client, "P-KEEP", "车削", defectItems: [defect]);

        using var response = await client.PutAsJsonAsync(
            $"{Processes}/{created["id"]!.GetValue<Guid>()}", new { version = created["version"]!.GetValue<long>(), values = new { name = "改名" } }, CancellationToken);

        var updated = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        updated["values"]!["defectItems"]!.AsArray().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Update_StaleVersion_ReturnsConflict()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "P-VER", "车削");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        (await client.PutAsJsonAsync($"{Processes}/{id}", new { version, values = new { name = "第一次" } }, CancellationToken)).EnsureSuccessStatusCode();

        using var response = await client.PutAsJsonAsync($"{Processes}/{id}", new { version, values = new { name = "第二次" } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_DuplicateCode_IsRejected()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "P-DUP", "车削");

        using var response = await PostAsync(client, "P-DUP", "另一个");

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("common.code.duplicated");
    }

    [Fact]
    public async Task DefectItem_SelectedByProcess_CannotBeDeletedOnlyDisabled()
    {
        using var client = fixture.CreateClient();
        var defect = await CreateDefectItemAsync(client, "D-USED", "毛刺");
        await CreateAsync(client, "P-USE", "车削", defectItems: [defect]);

        using var deleted = await client.DeleteAsync($"{DefectItems}/{defect}", CancellationToken);

        deleted.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await deleted.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("common.record.referenced");
    }

    [Fact]
    public async Task Delete_RemovesProcessWithRows_ThenFreesDefectItem()
    {
        using var client = fixture.CreateClient();
        var defect = await CreateDefectItemAsync(client, "D-FREE", "毛刺");
        var created = await CreateAsync(client, "P-DEL", "车削", defectItems: [defect]);

        using var deleted = await client.DeleteAsync($"{Processes}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        using var defectDeleted = await client.DeleteAsync($"{DefectItems}/{defect}", CancellationToken);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        defectDeleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Lookups_OnlyReturnEnabledTargets()
    {
        using var client = fixture.CreateClient();
        await CreateUserAsync(client, "u-on", "在职");
        await CreateUserAsync(client, "u-off", "离职", isEnabled: false);
        await CreateAsync(client, "P-ON", "启用工序");
        var off = await CreateAsync(client, "P-OFF", "停用工序");
        (await client.PutAsJsonAsync($"{Processes}/{off["id"]!.GetValue<Guid>()}", new { version = off["version"]!.GetValue<long>(), values = new { status = "disabled" } }, CancellationToken)).EnsureSuccessStatusCode();

        var users = await client.GetFromJsonAsync<JsonObject>($"{Processes}/report-user-lookup", CancellationToken);
        var processes = await client.GetFromJsonAsync<JsonObject>($"{Processes}/lookup", CancellationToken);

        users!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldContain("在职");
        users["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldNotContain("离职");
        processes!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldBe(["P-ON 启用工序"]);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string code, string name, Guid[]? reportUsers = null, Guid[]? defectItems = null)
    {
        var values = new JsonObject { ["code"] = code, ["name"] = name, ["processingType"] = "self_made" };
        if (reportUsers is not null)
        {
            values["reportUsers"] = new JsonArray([.. reportUsers.Select(id => (JsonNode)new JsonObject { ["userId"] = id })]);
        }

        if (defectItems is not null)
        {
            values["defectItems"] = new JsonArray([.. defectItems.Select(id => (JsonNode)new JsonObject { ["defectItemId"] = id })]);
        }

        return client.PostAsJsonAsync(Processes, new { values }, CancellationToken);
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string name, Guid[]? reportUsers = null, Guid[]? defectItems = null)
    {
        using var response = await PostAsync(client, code, name, reportUsers, defectItems);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, string name, bool isEnabled = true)
    {
        using var response = await client.PostAsJsonAsync(Users, new { account, name, phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), isEnabled }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task SetUserEnabledAsync(HttpClient client, Guid id, bool isEnabled)
    {
        var user = await client.GetFromJsonAsync<JsonObject>($"{Users}/{id}", CancellationToken);
        using var response = await client.PutAsJsonAsync(
            $"{Users}/{id}",
            new { account = user!["account"]!.GetValue<string>(), name = user["name"]!.GetValue<string>(), phone = user["phone"]!.GetValue<string>(), isEnabled, version = user["version"]!.GetValue<long>() },
            CancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static async Task<Guid> CreateDefectItemAsync(HttpClient client, string code, string name, string? status = null)
    {
        using var response = await client.PostAsJsonAsync(DefectItems, new { values = new { code, name, status } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code, string fieldError)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body)!.AsObject();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        problem["errors"]!.AsArray().Select(error => $"{error!["field"]}:{error["code"]}").ShouldContain(fieldError, body);
    }
}
