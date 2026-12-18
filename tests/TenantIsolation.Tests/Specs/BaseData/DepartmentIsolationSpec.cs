using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>部门接口（BE-101）的跨租户用例：其他租户读不到、列不出、改不了、删不掉；编码与上级都只在本租户内解析。</summary>
public sealed class DepartmentIsolationSpec : TenantIsolationSpec
{
    private const string Departments = "/api/basedata/departments";
    private const string Department = "/api/basedata/departments/{id:guid}";
    private const string Query = "/api/basedata/departments/query";
    private const string Export = "/api/basedata/departments/export";
    private const string Lookup = "/api/basedata/departments/lookup";
    private const string MyDepartments = "/api/basedata/me/departments";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Departments, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, parentId: null, cancellationToken);

            // 其他租户读不到
            using var read = await other.SendAsync(HttpMethod.Get, $"{Departments}/{created.Id}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);

            // 其他租户不能把本租户的部门当作上级（按「不存在」处理）
            using var asParent = await other.SendAsync(
                HttpMethod.Post, Departments, new { values = new { code = UniqueCode(), name = "越权下级", parentId = created.Id } }, cancellationToken);
            asParent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            // 编码唯一性按租户判定：其他租户可使用同一编码
            var sameCode = await CreateAsync(other, code, parentId: null, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);
        }),

        // 「我所属的部门」只由令牌里的租户与用户决定，不接收资源标识；这里验证其他租户中的部门 / 用户归属不会出现在本租户的响应里
        CrossTenantCase.Custom("GET", MyDepartments, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            await owner.PostAsync<JsonElement>(
                "/api/basedata/users",
                new { values = new { account = "u-" + UniqueCode(), name = "成员", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999), departmentIds = new[] { created.Id } } },
                cancellationToken);

            foreach (var client in new[] { owner, other })
            {
                var mine = await client.GetAsync<JsonElement>(MyDepartments, cancellationToken);
                mine.GetProperty("items").EnumerateArray()
                    .Any(item => item.GetProperty("id").GetGuid() == created.Id).ShouldBeFalse("令牌用户不属于该部门，不应列出");
            }
        }),

        CrossTenantCase.NotListed("GET", Departments, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(Departments, Marker: created.Code);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } },
                Marker: created.Id.ToString());
        }),

        CrossTenantCase.NotListed("GET", Lookup, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(Lookup, Marker: created.Code);
        }),

        CrossTenantCase.Custom("POST", Export, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            var request = new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } };

            using var mine = await owner.SendAsync(HttpMethod.Post, Export, request, cancellationToken);
            using var theirs = await other.SendAsync(HttpMethod.Post, Export, request, cancellationToken);

            mine.StatusCode.ShouldBe(HttpStatusCode.OK);
            theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
            // 其他租户的导出里只有表头，文件明显小于含数据行的本租户导出
            (await theirs.Content.ReadAsByteArrayAsync(cancellationToken)).Length
                .ShouldBeLessThan((await mine.Content.ReadAsByteArrayAsync(cancellationToken)).Length);
        }),

        CrossTenantCase.NotFound("GET", Department, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest($"{Departments}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Department, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(
                $"{Departments}/{created.Id}",
                new { version = created.Version, values = new { code = created.Code, name = "改名" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Department, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest($"{Departments}/{created.Id}");
        }),
    ];

    private static async Task<CreatedDepartment> CreateAsync(TenantClient client, string code, Guid? parentId, CancellationToken cancellationToken)
    {
        var record = await client.PostAsync<JsonElement>(Departments, new { values = new { code, name = "部门-" + code, parentId } }, cancellationToken);
        return new CreatedDepartment(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "D-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedDepartment(Guid Id, long Version, string Code);
}
