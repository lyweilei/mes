using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace BaseData.IntegrationTests;

/// <summary>换绑手机号（F-A06，BE-103）：新号码验证码 → 资料与登录账号同时换号 → 旧号码释放 → 换绑记入操作日志。每个用例用新租户。</summary>
public class UserPhoneChangeTests(BaseDataHostFixture fixture)
{
    private const string Users = "/api/basedata/users";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Change_WithValidCode_MovesAccountToNewPhone_AndReleasesOldOne()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());
        var oldPhone = user["phone"]!.GetValue<string>();
        var newPhone = Phone();

        await SendCodeAsync(client, user, newPhone);
        var changed = await ChangeAsync(client, user, newPhone, fixture.Sms.LastCodeSentTo(newPhone));

        changed["phone"]!.GetValue<string>().ShouldBe(newPhone);
        (await AccountUserIdAsync(newPhone)).ShouldBe(user["id"]!.GetValue<Guid>());
        (await AccountUserIdAsync(oldPhone)).ShouldBeNull();

        // 旧号码释放：可以给新用户使用
        var reuse = await CreateAsync(client, "u-2", oldPhone);
        reuse["phone"]!.GetValue<string>().ShouldBe(oldPhone);
    }

    [Fact]
    public async Task Change_IsRecordedInAuditLog_WithOldAndNewPhone()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());
        var oldPhone = user["phone"]!.GetValue<string>();
        var newPhone = Phone();
        await SendCodeAsync(client, user, newPhone);
        await ChangeAsync(client, user, newPhone, fixture.Sms.LastCodeSentTo(newPhone));

        var logs = await client.GetFromJsonAsync<JsonObject>($"/api/kernel/audit-logs/records/basedata.user/{user["id"]}", CancellationToken);

        var change = logs!["items"]!.AsArray()
            .Where(item => item!["action"]!.GetValue<string>() == "update")
            .SelectMany(item => item!["changes"]!.AsArray())
            .Single(item => item!["field"]!.GetValue<string>() == "phone")!;
        change["old"]!.GetValue<string>().ShouldBe(oldPhone);
        change["new"]!.GetValue<string>().ShouldBe(newPhone);
    }

    [Fact]
    public async Task Change_WithWrongCode_IsRejected_AndNothingChanges()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());
        var oldPhone = user["phone"]!.GetValue<string>();
        var newPhone = Phone();
        await SendCodeAsync(client, user, newPhone);

        using var response = await PostChangeAsync(client, user, newPhone, "000000" == fixture.Sms.LastCodeSentTo(newPhone) ? "111111" : "000000");

        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("auth.sms.code_invalid");
        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        (await UserTestApi.GetAsync(client, user["id"]!, CancellationToken))["phone"]!.GetValue<string>().ShouldBe(oldPhone);
        (await AccountUserIdAsync(oldPhone)).ShouldBe(user["id"]!.GetValue<Guid>());
        (await AccountUserIdAsync(newPhone)).ShouldBeNull();
    }

    [Fact]
    public async Task Change_WithoutRequestingCode_IsRejected()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());

        using var response = await PostChangeAsync(client, user, Phone(), "123456");

        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SendCode_ToOccupiedPhone_ReturnsOccupied_WithoutSendingSms()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());
        var other = await CreateAsync(client, "u-2", Phone());

        using var response = await client.PostAsJsonAsync($"{Users}/{user["id"]}/phone-change-codes", new { newPhone = other["phone"]!.GetValue<string>() }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await response.Content.ReadAsStringAsync(CancellationToken));
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("auth.phone.occupied");
        fixture.Sms.CodesSentTo(other["phone"]!.GetValue<string>()).ShouldBeEmpty();
    }

    [Fact]
    public async Task SendCode_SameAsCurrentOrMalformed_IsRejected()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());

        using var same = await client.PostAsJsonAsync($"{Users}/{user["id"]}/phone-change-codes", new { newPhone = user["phone"]!.GetValue<string>() }, CancellationToken);
        using var bad = await client.PostAsJsonAsync($"{Users}/{user["id"]}/phone-change-codes", new { newPhone = "123" }, CancellationToken);

        same.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await same.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("basedata.user.phone_unchanged");
        bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Change_WithStaleVersion_Returns409()
    {
        using var client = fixture.CreateClient();
        var user = await CreateAsync(client, "u-1", Phone());
        var newPhone = Phone();
        await SendCodeAsync(client, user, newPhone);
        user["version"] = user["version"]!.GetValue<long>() + 1000;

        using var response = await PostChangeAsync(client, user, newPhone, fixture.Sms.LastCodeSentTo(newPhone));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact]
    public async Task Change_WithoutUpdatePermission_IsForbidden()
    {
        using var client = fixture.CreateClient(enforcePermissions: true);

        using var send = await client.PostAsJsonAsync($"{Users}/{Guid.CreateVersion7()}/phone-change-codes", new { newPhone = Phone() }, CancellationToken);
        using var change = await client.PostAsJsonAsync($"{Users}/{Guid.CreateVersion7()}/phone", new { newPhone = Phone(), code = "123456", version = 1 }, CancellationToken);

        send.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        change.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static string Phone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonObject> CreateAsync(HttpClient client, string account, string phone)
    {
        using var response = await client.PostAsJsonAsync(Users, new { values = new { account, name = "用户-" + account, phone } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return UserTestApi.Flatten((await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!);
    }

    private static async Task SendCodeAsync(HttpClient client, JsonObject user, string newPhone)
    {
        using var response = await client.PostAsJsonAsync($"{Users}/{user["id"]}/phone-change-codes", new { newPhone }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static Task<HttpResponseMessage> PostChangeAsync(HttpClient client, JsonObject user, string newPhone, string code) =>
        client.PostAsJsonAsync($"{Users}/{user["id"]}/phone", new { newPhone, code, version = user["version"]!.GetValue<long>() }, CancellationToken);

    private static async Task<JsonObject> ChangeAsync(HttpClient client, JsonObject user, string newPhone, string code)
    {
        using var response = await PostChangeAsync(client, user, newPhone, code);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return UserTestApi.Flatten((await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!);
    }

    /// <summary>以超级用户读平台层账号对应的用户 ID（绕过 RLS）；号码没有账号返回 null。</summary>
    private async Task<Guid?> AccountUserIdAsync(string phone)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("SELECT user_id FROM platform.tenant_user_account WHERE phone = @phone", connection);
        command.Parameters.AddWithValue("phone", phone);
        return (Guid?)await command.ExecuteScalarAsync(CancellationToken);
    }
}
