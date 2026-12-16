using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>按 ID 批量取用户姓名（FE-206 跟进，ADR 0067）：只要登录；含已停用用户；只返回 ID 与姓名；一次至多 100 个。</summary>
public class UserNamesApiTests(BaseDataHostFixture fixture)
{
    private const string Users = "/api/basedata/users";
    private const string Names = "/api/basedata/users/names";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutAnyRole_ResolvesEnabledAndDisabledUsers_AndExposesOnlyIdAndName()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var caller = await CreateUserAsync(setup, "n-caller", "调用者");
        var active = await CreateUserAsync(setup, "n-active", "在职同事");
        var disabled = await CreateUserAsync(setup, "n-disabled", "已停用同事");
        await DisableAsync(setup, disabled);

        // 无任何角色：用户详情被拒绝，姓名接口可用
        using var client = fixture.CreateClient(tenantId, caller["id"]!.GetValue<Guid>(), enforcePermissions: true);
        using var denied = await client.GetAsync($"{Users}/{active["id"]}", CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var raw = await client.GetStringAsync(Query(active, disabled), CancellationToken);
        var items = JsonNode.Parse(raw)!["items"]!.AsArray();

        items.Count.ShouldBe(2);
        items.Single(item => item!["id"]!.GetValue<Guid>() == active["id"]!.GetValue<Guid>())!["name"]!.GetValue<string>().ShouldBe("在职同事");
        items.Single(item => item!["id"]!.GetValue<Guid>() == disabled["id"]!.GetValue<Guid>())!["name"]!.GetValue<string>().ShouldBe("已停用同事");
        foreach (var item in items)
        {
            item!.AsObject().Select(pair => pair.Key).Order().ShouldBe(["id", "name"]);
        }

        raw.ShouldNotContain("phone");
        raw.ShouldNotContain("account");
        raw.ShouldNotContain("departmentIds");
    }

    [Fact]
    public async Task UnknownIds_AreOmitted_AndEmptyIdsReturnsEmpty()
    {
        using var client = fixture.CreateClient();
        var known = await CreateUserAsync(client, "n-known", "已知用户");

        var body = await client.GetFromJsonAsync<JsonObject>($"{Names}?ids={known["id"]}&ids={Guid.CreateVersion7()}", CancellationToken);
        body!["items"]!.AsArray().Select(item => item!["name"]!.GetValue<string>()).ShouldBe(["已知用户"]);

        var empty = await client.GetFromJsonAsync<JsonObject>(Names, CancellationToken);
        empty!["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task MoreThanMaxIds_IsRejected_AndDuplicatesAreNotCounted()
    {
        using var client = fixture.CreateClient();
        var ids = Enumerable.Range(0, 101).Select(_ => Guid.CreateVersion7()).ToList();

        using var tooMany = await client.GetAsync(Names + "?" + string.Join('&', ids.Select(id => $"ids={id}")), CancellationToken);
        tooMany.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var atLimit = ids.Take(100).ToList();
        var duplicated = atLimit.Concat(atLimit.Take(1));
        using var ok = await client.GetAsync(Names + "?" + string.Join('&', duplicated.Select(id => $"ids={id}")), CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string Query(params JsonObject[] users) =>
        Names + "?" + string.Join('&', users.Select(user => $"ids={user["id"]}"));

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonObject> CreateUserAsync(HttpClient client, string account, string name)
    {
        using var response = await client.PostAsJsonAsync(Users, new { account, name, phone = UniquePhone() }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task DisableAsync(HttpClient client, JsonObject user)
    {
        using var response = await client.PutAsJsonAsync(
            $"{Users}/{user["id"]}",
            new { name = user["name"]!.GetValue<string>(), departmentIds = Array.Empty<Guid>(), isEnabled = false, version = user["version"]!.GetValue<long>() },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }
}
