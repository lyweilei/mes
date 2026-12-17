using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>用户候选接口（FE-206 跟进，ADR 0066）：只要登录；只含启用用户；只返回 ID / 姓名 / 账号，不含手机号；不受数据范围限制。</summary>
public class UserLookupApiTests(BaseDataHostFixture fixture)
{
    private const string Users = "/api/basedata/users";
    private const string Lookup = "/api/basedata/users/lookup";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutAnyRole_ListsEnabledUsersOnly_AndExposesNoPhone()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var caller = await CreateUserAsync(setup, "u-caller", "调用者");
        await CreateUserAsync(setup, "u-active", "在职同事");
        var disabled = await CreateUserAsync(setup, "u-disabled", "已停用同事");
        await DisableAsync(setup, disabled);

        // 无任何角色：用户列表被拒绝，候选接口可用
        using var client = fixture.CreateClient(tenantId, caller["id"]!.GetValue<Guid>(), enforcePermissions: true);
        using var denied = await client.GetAsync(Users, CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var raw = await client.GetStringAsync(Lookup, CancellationToken);
        var body = JsonNode.Parse(raw)!.AsObject();

        var items = body["items"]!.AsArray();
        items.Select(item => item!["attrs"]!["account"]!.GetValue<string>()).ShouldContain("u-active");
        items.Select(item => item!["attrs"]!["account"]!.GetValue<string>()).ShouldNotContain("u-disabled");
        items.Single(item => item!["attrs"]!["account"]!.GetValue<string>() == "u-active")!["label"]!.GetValue<string>().ShouldBe("在职同事");
        raw.ShouldNotContain("phone");
        raw.ShouldNotContain("departmentIds");
    }

    [Fact]
    public async Task Keyword_MatchesNameOrAccount_AndPaginates()
    {
        using var client = fixture.CreateClient();
        await CreateUserAsync(client, "kw-a", "张三");
        await CreateUserAsync(client, "kw-b", "李四");
        await CreateUserAsync(client, "kw-c", "王五");

        var byName = await client.GetFromJsonAsync<JsonObject>(Lookup + "?keyword=张三", CancellationToken);
        byName!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldBe(["张三"]);

        var byAccount = await client.GetFromJsonAsync<JsonObject>(Lookup + "?keyword=kw-b", CancellationToken);
        byAccount!["items"]!.AsArray().Select(item => item!["label"]!.GetValue<string>()).ShouldBe(["李四"]);

        var paged = await client.GetFromJsonAsync<JsonObject>(Lookup + "?keyword=kw-&page=2&pageSize=2", CancellationToken);
        paged!["total"]!.GetValue<long>().ShouldBe(3);
        paged["items"]!.AsArray().Count.ShouldBe(1);

        var capped = await client.GetFromJsonAsync<JsonObject>(Lookup + "?pageSize=1000", CancellationToken);
        capped!["pageSize"]!.GetValue<int>().ShouldBe(100);
    }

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
