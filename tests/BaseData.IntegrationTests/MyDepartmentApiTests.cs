using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>「我所属的部门」接口（FE-206 跟进）：只要登录；只返回自己所属且启用的部门；不依赖部门 / 用户查看权限。</summary>
public class MyDepartmentApiTests(BaseDataHostFixture fixture)
{
    private const string Departments = "/api/basedata/departments";
    private const string Users = "/api/basedata/users";
    private const string Mine = "/api/basedata/me/departments";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReturnsOnlyOwnEnabledDepartments_WithoutAnyFunctionPermission()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, UniquePhone(), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var d1 = await CreateDepartmentAsync(setup, "D-1");
        var d2 = await CreateDepartmentAsync(setup, "D-2");
        var d3 = await CreateDepartmentAsync(setup, "D-3");
        var other = await CreateDepartmentAsync(setup, "D-OTHER");
        var userId = await CreateUserAsync(setup, "u-mine", d1.Id, d2.Id, d3.Id);
        await CreateUserAsync(setup, "u-else", other.Id);
        (await DisableAsync(setup, d2)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // 无任何角色：部门列表被拒绝，但「我的部门」可用
        using var client = fixture.CreateClient(tenantId, userId, enforcePermissions: true);
        using var denied = await client.GetAsync(Departments, CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var mine = await client.GetFromJsonAsync<JsonObject>(Mine, CancellationToken);

        var items = mine!["items"]!.AsArray();
        items.Select(item => item!["code"]!.GetValue<string>()).ShouldBe(["D-1", "D-3"]);
        items[0]!["id"]!.GetValue<Guid>().ShouldBe(d1.Id);
        items[0]!["name"]!.GetValue<string>().ShouldBe("D-1");
    }

    [Fact]
    public async Task UserWithoutDepartments_ReturnsEmptyList()
    {
        using var client = fixture.CreateClient();

        var mine = await client.GetFromJsonAsync<JsonObject>(Mine, CancellationToken);

        mine!["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutUserInToken_ReturnsSessionExpired()
    {
        using var client = fixture.CreateClient(withUser: false);

        using var response = await client.GetAsync(Mine, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<(Guid Id, string Code, string Name, long Version)> CreateDepartmentAsync(HttpClient client, string code)
    {
        using var response = await client.PostAsJsonAsync(Departments, new { values = new { code, name = code } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        return (body["id"]!.GetValue<Guid>(), code, code, body["version"]!.GetValue<long>());
    }

    private static Task<HttpResponseMessage> DisableAsync(HttpClient client, (Guid Id, string Code, string Name, long Version) department) =>
        client.PutAsJsonAsync($"{Departments}/{department.Id}", new { values = new { department.Code, department.Name, status = "disabled" }, department.Version }, CancellationToken);

    private static async Task<Guid> CreateUserAsync(HttpClient client, string account, params Guid[] departmentIds)
    {
        using var response = await client.PostAsJsonAsync(Users, new { values = new { account, name = account, phone = UniquePhone(), departmentIds } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }
}
