using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>用户接口（BE-102）的跨租户用例：其他租户读不到、列不出、改不了；所属部门只在本租户内解析；账号在租户内唯一，手机号全平台唯一。</summary>
public sealed class UserIsolationSpec : TenantIsolationSpec
{
    private const string Users = "/api/basedata/users";
    private const string User = "/api/basedata/users/{id:guid}";
    private const string Query = "/api/basedata/users/query";
    private const string Export = "/api/basedata/users/export";
    private const string UserLookup = "/api/basedata/users/lookup";
    private const string UserNames = "/api/basedata/users/names";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Users, async (owner, other, cancellationToken) =>
        {
            var account = UniqueAccount();
            var created = await CreateAsync(owner, account, UniquePhone(), cancellationToken);

            using var read = await other.SendAsync(HttpMethod.Get, $"{Users}/{created.Id}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);

            // 账号唯一性按租户判定：其他租户可使用同一账号
            var sameAccount = await CreateAsync(other, account, UniquePhone(), cancellationToken);
            sameAccount.Id.ShouldNotBe(created.Id);

            // 手机号在租户内唯一：同一租户不能重复，且提示不显示占用方；其他租户可以使用同一手机号（登录靠工厂代码区分）
            using var samePhoneInOwnTenant = await owner.SendAsync(
                HttpMethod.Post, Users, new { values = new { account = UniqueAccount(), name = "重号", phone = created.Phone } }, cancellationToken);
            samePhoneInOwnTenant.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await samePhoneInOwnTenant.Content.ReadAsStringAsync(cancellationToken)).ShouldNotContain(created.Account);
            var samePhoneInOtherTenant = await CreateAsync(other, UniqueAccount(), created.Phone, cancellationToken);
            samePhoneInOtherTenant.Id.ShouldNotBe(created.Id);

            // 其他租户不能把本租户的部门当作所属部门（按「不存在」处理）
            var department = await owner.PostAsync<JsonElement>(Departments, new { values = new { code = UniqueAccount(), name = "部门" } }, cancellationToken);
            using var foreignDepartment = await other.SendAsync(
                HttpMethod.Post,
                Users,
                new { values = new { account = UniqueAccount(), name = "越权", phone = UniquePhone(), departmentIds = new[] { department.GetProperty("id").GetGuid() } } },
                cancellationToken);
            foreignDepartment.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "account", @operator = "eq", value = created.Account } } },
                Marker: created.Account);
        }),

        CrossTenantCase.Custom("POST", Export, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            var request = new { filters = new[] { new { field = "account", @operator = "eq", value = created.Account } } };

            using var mine = await owner.SendAsync(HttpMethod.Post, Export, request, cancellationToken);
            using var theirs = await other.SendAsync(HttpMethod.Post, Export, request, cancellationToken);

            mine.StatusCode.ShouldBe(HttpStatusCode.OK);
            theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await theirs.Content.ReadAsByteArrayAsync(cancellationToken)).Length
                .ShouldBeLessThan((await mine.Content.ReadAsByteArrayAsync(cancellationToken)).Length);
        }),

        CrossTenantCase.Custom("GET", "/api/basedata/users/quota", async (owner, other, cancellationToken) =>
        {
            // 「已用」只统计本租户的启用用户：本租户新增一个用户后，其他租户的已用数不变
            var before = await other.GetAsync<JsonElement>("/api/basedata/users/quota", cancellationToken);
            await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            var mine = await owner.GetAsync<JsonElement>("/api/basedata/users/quota", cancellationToken);
            var after = await other.GetAsync<JsonElement>("/api/basedata/users/quota", cancellationToken);

            mine.GetProperty("used").GetInt32().ShouldBeGreaterThan(0);
            after.GetProperty("used").GetInt32().ShouldBe(before.GetProperty("used").GetInt32());
        }),

        CrossTenantCase.NotListed("GET", UserLookup, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest(UserLookup, Marker: created.Account);
        }),

        CrossTenantCase.NotListed("GET", UserNames, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest($"{UserNames}?ids={created.Id}", Marker: "用户-" + created.Account);
        }),

        CrossTenantCase.NotFound("GET", User, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest($"{Users}/{created.Id}", Marker: created.Account);
        }),

        CrossTenantCase.NotFound("POST", User + "/phone-change-codes", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest($"{Users}/{created.Id}/phone-change-codes", new { newPhone = UniquePhone() }, Marker: created.Account);
        }),

        // 验证码拿不到时，本租户得到「验证码无效」(422)，其他租户必须是 404
        CrossTenantCase.Custom("POST", User + "/phone", async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            var body = new { newPhone = UniquePhone(), code = "123456", version = created.Version };
            using var own = await owner.SendAsync(HttpMethod.Post, $"{Users}/{created.Id}/phone", body, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            using var foreign = await other.SendAsync(HttpMethod.Post, $"{Users}/{created.Id}/phone", body, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.NotFound("PUT", User, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueAccount(), UniquePhone(), cancellationToken);
            return new CrossTenantRequest(
                $"{Users}/{created.Id}",
                new { values = new { account = created.Account, name = "改名", phone = created.Phone, status = "disabled" }, version = created.Version },
                Marker: created.Account);
        }),
    ];

    private const string Departments = "/api/basedata/departments";

    private static async Task<CreatedUser> CreateAsync(TenantClient client, string account, string phone, CancellationToken cancellationToken)
    {
        var record = await client.PostAsync<JsonElement>(Users, new { values = new { account, name = "用户-" + account, phone } }, cancellationToken);
        return new CreatedUser(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), account, phone);
    }

    private static string UniqueAccount() => "U-" + Guid.CreateVersion7().ToString("N")[^20..];

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed record CreatedUser(Guid Id, long Version, string Account, string Phone);
}
