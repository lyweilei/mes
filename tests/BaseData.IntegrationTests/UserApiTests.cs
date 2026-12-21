using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;
using static BaseData.IntegrationTests.UserTestApi;

namespace BaseData.IntegrationTests;

/// <summary>用户接口（F-B09，BE-102）：账号 / 手机号唯一、所属部门多选、启用停用与登录账号同步。每个用例用新租户。</summary>
public class UserApiTests(BaseDataHostFixture fixture)
{
    private const string Users = "/api/basedata/users";
    private const string Departments = "/api/basedata/departments";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsUserAndRegistersLoginAccount()
    {
        using var client = fixture.CreateClient();
        var phone = UniquePhone();

        var created = await CreateAsync(client, "u-001", "张三", phone);

        created["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        created["departmentIds"]!.AsArray().ShouldBeEmpty();
        var fetched = await UserTestApi.GetAsync(client, created["id"]!, CancellationToken);
        fetched["account"]!.GetValue<string>().ShouldBe("u-001");
        fetched["phone"]!.GetValue<string>().ShouldBe(phone);
        (await AccountStatusAsync(phone)).ShouldBe("active");
    }

    [Fact]
    public async Task Create_InvalidFields_ReturnsFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Users, new { values = new { account = " ", name = (string?)null, phone = "12345" } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["account:validation.required", "name:validation.required", "phone:validation.pattern"]);
    }

    [Fact]
    public async Task Create_DuplicatedAccount_Returns422()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "u-dup", "A", UniquePhone());

        using var response = await client.PostAsJsonAsync(Users, new { values = new { account = "u-dup", name = "B", phone = UniquePhone() } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    [Fact]
    public async Task Create_PhoneUsedByAnotherTenant_Succeeds()
    {
        var phone = UniquePhone();
        using var first = fixture.CreateClient();
        await CreateAsync(first, "u-1", "A", phone);

        using var second = fixture.CreateClient();
        using var response = await second.PostAsJsonAsync(Users, new { values = new { account = "u-2", name = "B", phone } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task Create_PhoneUsedInSameTenant_ReturnsOccupied_AndLeavesNoUser()
    {
        var phone = UniquePhone();
        using var client = fixture.CreateClient();
        await CreateAsync(client, "u-1", "A", phone);

        using var response = await client.PostAsJsonAsync(Users, new { values = new { account = "u-2", name = "B", phone } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "auth.phone.occupied");
        (await UserTestApi.QueryAsync(client, CancellationToken)).Count.ShouldBe(1, "账号登记失败时用户事务应回滚");
    }

    [Fact]
    public async Task Create_WithDepartments_ReturnsThemAndRejectsUnknownOrDisabled()
    {
        using var client = fixture.CreateClient();
        var a = await CreateDepartmentAsync(client, "D-A", isEnabled: true);
        var b = await CreateDepartmentAsync(client, "D-B", isEnabled: true);
        var disabled = await CreateDepartmentAsync(client, "D-X", isEnabled: false);

        using var duplicated = await client.PostAsJsonAsync(Users, new { values = new { account = "u-0", name = "A", phone = UniquePhone(), departmentIds = new[] { a, a } } }, CancellationToken);
        FieldErrors(await ReadProblemAsync(duplicated, HttpStatusCode.BadRequest, "common.validation.failed")).ShouldBe(["departmentIds:validation.reference_invalid"]);

        var created = await CreateAsync(client, "u-1", "A", UniquePhone(), [a, b]);
        created["departmentIds"]!.AsArray().Select(id => id!.GetValue<Guid>()).Order().ShouldBe(new[] { a, b }.Order());

        using var unknown = await client.PostAsJsonAsync(Users, new { values = new { account = "u-2", name = "B", phone = UniquePhone(), departmentIds = new[] { Guid.CreateVersion7() } } }, CancellationToken);
        var problem = await ReadProblemAsync(unknown, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["departmentIds:validation.reference_invalid"]);

        using var off = await client.PostAsJsonAsync(Users, new { values = new { account = "u-3", name = "C", phone = UniquePhone(), departmentIds = new[] { disabled } } }, CancellationToken);
        await ReadProblemAsync(off, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
    }

    [Fact]
    public async Task Update_ReplacesDepartments_AndKeepsAlreadyAssignedDisabledOne()
    {
        using var client = fixture.CreateClient();
        var a = await CreateDepartmentAsync(client, "D-A", isEnabled: true);
        var b = await CreateDepartmentAsync(client, "D-B", isEnabled: true);
        var user = await CreateAsync(client, "u-1", "A", UniquePhone(), [a]);

        var moved = await UpdateAsync(client, user, departmentIds: [b]);
        moved["departmentIds"]!.AsArray().Select(id => id!.GetValue<Guid>()).ShouldBe([b]);

        // 部门后来被停用：用户继续保留它，修改其他内容不受影响
        var department = await client.GetFromJsonAsync<JsonObject>($"{Departments}/{b}", CancellationToken);
        using var disable = await client.PutAsJsonAsync($"{Departments}/{b}", new { values = new { code = "D-B", name = "D-B", status = "disabled" }, version = department!["version"]!.GetValue<long>() }, CancellationToken);
        disable.StatusCode.ShouldBe(HttpStatusCode.OK);
        var renamed = await UpdateAsync(client, moved, name: "A2", departmentIds: [b]);
        renamed["name"]!.GetValue<string>().ShouldBe("A2");

        var cleared = await UpdateAsync(client, renamed, departmentIds: []);
        cleared["departmentIds"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Update_AccountOrPhoneChange_IsRejected()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-lock", "A", UniquePhone());

        using var account = await PutAsync(client, user, account: "u-new");
        await ReadProblemAsync(account, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");

        using var phone = await PutAsync(client, user, phone: UniquePhone());
        var problem = await ReadProblemAsync(phone, HttpStatusCode.UnprocessableEntity, "perm.field.readonly");
        problem["args"]!["field"]!.GetValue<string>().ShouldBe("phone");
    }

    [Fact]
    public async Task Update_StaleVersion_Returns409_AndMissingVersionIsRequired()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-v", "A", UniquePhone());
        await UpdateAsync(client, user, name: "A2");

        using var stale = await PutAsync(client, user, name: "A3");
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");

        using var missing = await client.PutAsJsonAsync($"{Users}/{user["id"]}", new { values = new { name = "A4" } }, CancellationToken);
        var problem = await ReadProblemAsync(missing, HttpStatusCode.BadRequest, "common.validation.failed");
        FieldErrors(problem).ShouldBe(["version:validation.required"]);
    }

    [Fact]
    public async Task DisableAndEnable_SyncLoginAccount()
    {
        using var client = fixture.CreateClient();
        var phone = UniquePhone();
        var user = await CreateAsync(client, "u-1", "A", phone);

        var disabled = await UpdateAsync(client, user, isEnabled: false);
        disabled["isEnabled"]!.GetValue<bool>().ShouldBeFalse();
        (await AccountStatusAsync(phone)).ShouldBe("disabled");

        var enabled = await UpdateAsync(client, disabled, isEnabled: true);
        enabled["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        (await AccountStatusAsync(phone)).ShouldBe("active");
    }

    [Fact]
    public async Task Create_Disabled_RegistersDisabledAccount()
    {
        using var client = fixture.CreateClient();
        var phone = UniquePhone();

        await CreateAsync(client, "u-off", "A", phone, isEnabled: false);

        (await AccountStatusAsync(phone)).ShouldBe("disabled");
    }

    [Fact]
    public async Task List_FiltersByKeywordDepartmentAndStatus_AndPages()
    {
        using var client = fixture.CreateClient();
        var dept = await CreateDepartmentAsync(client, "D-1", isEnabled: true);
        await CreateAsync(client, "u-001", "张三", UniquePhone(), [dept]);
        await CreateAsync(client, "u-002", "李四", UniquePhone());
        await CreateAsync(client, "u-003", "王五_x", UniquePhone(), isEnabled: false);

        static object Contains(string value) => UserTestApi.Filter("name", "contains", value);

        (await UserTestApi.QueryAsync(client, CancellationToken)).Select(Account).ShouldBe(["u-001", "u-002", "u-003"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, Contains("李"))).Select(Account).ShouldBe(["u-002"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "contains", "U-00"))).Select(Account).ShouldBe(["u-001", "u-002", "u-003"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, Contains("_x"))).Select(Account).ShouldBe(["u-003"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, Contains("%"))).ShouldBeEmpty("通配符按字面匹配");
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("departmentIds", "contains", dept))).Select(Account).ShouldBe(["u-001"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("departmentIds", "in", new[] { dept }))).Select(Account).ShouldBe(["u-001"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("departmentIds", "isEmpty"))).Select(Account).ShouldBe(["u-002", "u-003"]);
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("status", "eq", "disabled"))).Select(Account).ShouldBe(["u-003"]);

        var (page, total) = await UserTestApi.QueryPageAsync(client, 2, 2, CancellationToken);
        total.ShouldBe(3);
        page.Select(item => Account(item)).ShouldBe(["u-003"]);

        using var bad = await client.PostAsJsonAsync(Users + "/query", new { pageSize = 0 }, CancellationToken);
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DeleteDepartmentWithUsers_IsRejected_AndLeaderMustBeUser()
    {
        using var client = fixture.CreateClient();
        var dept = await CreateDepartmentAsync(client, "D-1", isEnabled: true);
        var user = await CreateAsync(client, "u-1", "A", UniquePhone(), [dept]);

        using var rejected = await client.DeleteAsync($"{Departments}/{dept}", CancellationToken);
        await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "common.record.referenced");

        // 负责人可以是任一用户，不要求属于该部门；同样可以设置到另一个部门
        var other = await CreateDepartmentAsync(client, "D-2", isEnabled: true, leaderUserId: user["id"]!.GetValue<Guid>());
        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Departments}/{other}", CancellationToken);
        fetched!["values"]!["leaderUserId"]!.GetValue<Guid>().ShouldBe(user["id"]!.GetValue<Guid>());

        // 清空所属部门后，原部门可以删除
        await UpdateAsync(client, user, departmentIds: []);
        using var deleted = await client.DeleteAsync($"{Departments}/{dept}", CancellationToken);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DepartmentLeader_DisabledUser_IsRejectedWhenNewlySelected()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-off", "停用的人", UniquePhone(), isEnabled: false);

        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code = "D-1", name = "A", leaderUserId = user["id"] } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.record.disabled");
        problem["args"]!["name"]!.GetValue<string>().ShouldBe("停用的人");
    }

    private static string Account(JsonNode item) => item["account"]!.GetValue<string>();

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Task<JsonObject> CreateAsync(
        HttpClient client, string account, string name, string phone, Guid[]? departmentIds = null, bool isEnabled = true) =>
        UserTestApi.CreateAsync(client, account, name, phone, CancellationToken, departmentIds, isEnabled);

    private static async Task<Guid> CreateDepartmentAsync(HttpClient client, string code, bool isEnabled, Guid? leaderUserId = null)
    {
        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code, name = code, status = isEnabled ? "active" : "disabled", leaderUserId } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static Task<HttpResponseMessage> PutAsync(
        HttpClient client, JsonObject user, string? name = null, string? account = null, string? phone = null, Guid[]? departmentIds = null, bool? isEnabled = null) =>
        UserTestApi.PutAsync(client, user, CancellationToken, values =>
        {
            if (name is not null)
            {
                values["name"] = name;
            }

            if (account is not null)
            {
                values["account"] = account;
            }

            if (phone is not null)
            {
                values["phone"] = phone;
            }

            if (departmentIds is not null)
            {
                values["departmentIds"] = new JsonArray([.. departmentIds.Select(id => (JsonNode?)JsonValue.Create(id))]);
            }

            if (isEnabled is { } enabled)
            {
                values["status"] = enabled ? "active" : "disabled";
            }
        });

    private static async Task<JsonObject> UpdateAsync(
        HttpClient client, JsonObject user, string? name = null, Guid[]? departmentIds = null, bool? isEnabled = null)
    {
        using var response = await PutAsync(client, user, name, departmentIds: departmentIds, isEnabled: isEnabled);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return UserTestApi.Flatten((await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken)).ShouldNotBeNull());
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

    /// <summary>以超级用户读平台层账号状态（绕过 RLS）；没有账号返回 null。</summary>
    private async Task<string?> AccountStatusAsync(string phone)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("SELECT status FROM platform.tenant_user_account WHERE phone = @phone", connection);
        command.Parameters.AddWithValue("phone", phone);
        return (string?)await command.ExecuteScalarAsync(CancellationToken);
    }

    [Fact]
    public async Task Create_AtLimit_IsRejected_AndDisabledUsersTakeNoSeat()
    {
        var tenantId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenantId);
        fixture.SetUserLimit(tenantId, 2);
        await CreateAsync(client, "u-1", "A", UniquePhone());
        await CreateAsync(client, "u-2", "B", UniquePhone());

        var phone = UniquePhone();
        using var rejected = await client.PostAsJsonAsync(Users, new { values = new { account = "u-3", name = "C", phone } }, CancellationToken);
        var problem = await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "basedata.user.limit_reached");
        problem["args"]!["used"]!.GetValue<int>().ShouldBe(2);
        problem["args"]!["limit"]!.GetValue<int>().ShouldBe(2);
        (await AccountStatusAsync(phone)).ShouldBeNull("被拒绝的新增不应留下登录账号");

        // 停用的用户不占名额：能新增停用用户，停用一个启用用户后也能再新增
        await CreateAsync(client, "u-off", "D", UniquePhone(), isEnabled: false);
        var quota = await client.GetFromJsonAsync<JsonObject>(Users + "/quota", CancellationToken);
        quota!["used"]!.GetValue<int>().ShouldBe(2);
        quota["limit"]!.GetValue<int>().ShouldBe(2);
        quota["canAdd"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task Enable_AtLimit_IsRejected_UntilASeatIsFreed()
    {
        var tenantId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenantId);
        fixture.SetUserLimit(tenantId, 1);
        var first = await CreateAsync(client, "u-1", "A", UniquePhone());
        var off = await CreateAsync(client, "u-off", "B", UniquePhone(), isEnabled: false);

        using var rejected = await PutAsync(client, off, isEnabled: true);
        await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "basedata.user.limit_reached");
        (await AccountStatusAsync(off["phone"]!.GetValue<string>())).ShouldBe("disabled");

        // 已启用用户修改其他内容不受限制；停用后空出名额，再启用成功
        var renamed = await UpdateAsync(client, first, name: "A2");
        var freed = await UpdateAsync(client, renamed, isEnabled: false);
        var enabled = await UpdateAsync(client, off, isEnabled: true);
        enabled["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        freed["isEnabled"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task LimitLoweredBelowUsed_KeepsExistingUsers_ButBlocksNewOnes()
    {
        var tenantId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenantId);
        var a = await CreateAsync(client, "u-1", "A", UniquePhone());
        await CreateAsync(client, "u-2", "B", UniquePhone());
        await CreateAsync(client, "u-3", "C", UniquePhone());

        fixture.SetUserLimit(tenantId, 1); // 运营调低购买数

        var quota = await client.GetFromJsonAsync<JsonObject>(Users + "/quota", CancellationToken);
        quota!["used"]!.GetValue<int>().ShouldBe(3);
        quota["canAdd"]!.GetValue<bool>().ShouldBeFalse();
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("status", "eq", "active"))).Count.ShouldBe(3, "不自动停用任何人");
        await UpdateAsync(client, a, name: "A2"); // 已有用户照常使用

        using var rejected = await client.PostAsJsonAsync(Users, new { values = new { account = "u-4", name = "D", phone = UniquePhone() } }, CancellationToken);
        await ReadProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "basedata.user.limit_reached");
    }

    [Fact]
    public async Task ConcurrentCreates_NeverExceedLimit()
    {
        var tenantId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenantId);
        fixture.SetUserLimit(tenantId, 3);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(index =>
            client.PostAsJsonAsync(Users, new { values = new { account = $"u-{index}", name = "N", phone = UniquePhone() } }, CancellationToken)));

        responses.Count(response => response.StatusCode == HttpStatusCode.Created).ShouldBe(3);
        responses.Count(response => response.StatusCode == HttpStatusCode.UnprocessableEntity).ShouldBe(5);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Provisioning_AdminIgnoresLimit_AndCountsAsUsed()
    {
        var tenantId = Guid.CreateVersion7();
        fixture.SetUserLimit(tenantId, 1);

        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);

        using var client = fixture.CreateClient(tenantId);
        var quota = await client.GetFromJsonAsync<JsonObject>(Users + "/quota", CancellationToken);
        quota!["used"]!.GetValue<int>().ShouldBe(1);
        quota["canAdd"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task Quota_WithoutConfiguredLimit_IsUnlimited()
    {
        using var client = fixture.CreateClient();

        var quota = await client.GetFromJsonAsync<JsonObject>(Users + "/quota", CancellationToken);

        quota!["limit"].ShouldBeNull();
        quota["canAdd"]!.GetValue<bool>().ShouldBeTrue();
    }
}
