using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace BaseData.IntegrationTests;

/// <summary>租户管理员（PRD F-A07）：开通租户时自动生成、每个租户唯一、不能停用也不能删除。</summary>
public class TenantAdminTests(BaseDataHostFixture fixture)
{
    private const string Users = "/api/basedata/users";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Provisioning_CreatesTheOnlyAdmin_WithLoginAccount()
    {
        var tenantId = Guid.CreateVersion7();
        var phone = UniquePhone();

        await fixture.ProvisionTenantAsync(tenantId, phone, CancellationToken);

        using var client = fixture.CreateClient(tenantId);
        var admin = (await ListAsync(client)).ShouldHaveSingleItem();
        admin["isTenantAdmin"]!.GetValue<bool>().ShouldBeTrue();
        admin["account"]!.GetValue<string>().ShouldBe("admin");
        admin["phone"]!.GetValue<string>().ShouldBe(phone);
        admin["isEnabled"]!.GetValue<bool>().ShouldBeTrue();
        (await ScalarAsync("SELECT status FROM platform.tenant_user_account WHERE phone = @p", ("p", phone))).ShouldBe("active");
    }

    [Fact]
    public async Task Provisioning_IsIdempotent_RetryDoesNotCreateSecondAdmin()
    {
        var tenantId = Guid.CreateVersion7();
        var phone = UniquePhone();

        await fixture.ProvisionTenantAsync(tenantId, phone, CancellationToken);
        await fixture.ProvisionTenantAsync(tenantId, phone, CancellationToken);

        using var client = fixture.CreateClient(tenantId);
        (await ListAsync(client)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Provisioning_SamePhoneInAnotherTenant_CreatesAdminInBoth()
    {
        var phone = UniquePhone();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(first, phone, CancellationToken);
        await fixture.ProvisionTenantAsync(second, phone, CancellationToken);

        foreach (var tenantId in new[] { first, second })
        {
            using var client = fixture.CreateClient(tenantId);
            (await ListAsync(client)).ShouldHaveSingleItem();
        }
    }

    [Fact]
    public async Task Admin_CannotBeDisabled_ButCanBeRenamedAndAssignedToDepartments()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        using var client = fixture.CreateClient(tenantId);
        var admin = await UserTestApi.GetAsync(client, (await ListAsync(client)).Single()["id"]!.GetValue<Guid>(), CancellationToken);

        using var disable = await PutAsync(client, admin, name: "管理员", isEnabled: false);
        await ReadProblemAsync(disable, HttpStatusCode.UnprocessableEntity, "basedata.user.admin_protected");

        using var department = await client.PostAsJsonAsync("/api/basedata/departments", new { values = new { code = "D-1", name = "总部" } }, CancellationToken);
        var departmentId = (await department.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var rename = await PutAsync(client, admin, name: "老板", isEnabled: true, departmentIds: [departmentId]);
        rename.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = UserTestApi.Flatten((await rename.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!);
        updated["name"]!.GetValue<string>().ShouldBe("老板");
        updated["isTenantAdmin"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task OrdinaryCreate_NeverProducesAdmin_EvenIfRequestClaimsIt()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        using var client = fixture.CreateClient(tenantId);

        using var response = await client.PostAsJsonAsync(
            Users, new { values = new { account = "u-1", name = "张三", phone = UniquePhone(), isTenantAdmin = true } }, CancellationToken);

        // isTenantAdmin 是只读字段：请求里带它被拒；不带则永远不是管理员。
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        using var ordinary = await client.PostAsJsonAsync(
            Users, new { values = new { account = "u-1", name = "张三", phone = UniquePhone() } }, CancellationToken);
        ordinary.StatusCode.ShouldBe(HttpStatusCode.Created);
        UserTestApi.Flatten((await ordinary.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!)["isTenantAdmin"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task Database_RejectsSecondAdminInTheSameTenant()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO basedata.app_user (id, tenant_id, account, name, phone, status, is_tenant_admin, created_at, created_by, updated_at, updated_by)
            VALUES (@id, @tenant, 'admin2', 'x', '19900000000', 'active', true, now(), @id, now(), @id)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenantId);

        var failure = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(CancellationToken));

        failure.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
        failure.ConstraintName.ShouldBe("ux_app_user_tenant_id_admin");
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<List<JsonObject>> ListAsync(HttpClient client)
    {
        return await UserTestApi.QueryAsync(client, CancellationToken);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, JsonObject user, string name, bool isEnabled, Guid[]? departmentIds = null) =>
        UserTestApi.PutAsync(
            client,
            user,
            CancellationToken,
            values =>
            {
                values["name"] = name;
                values["departmentIds"] = new JsonArray([.. (departmentIds ?? []).Select(id => JsonValue.Create(id))]);
                values["status"] = isEnabled ? "active" : "disabled";
            });

    private static async Task ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }

    private async Task<string?> ScalarAsync(string sql, (string Name, object Value) parameter)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return (string?)await command.ExecuteScalarAsync(CancellationToken);
    }
}
