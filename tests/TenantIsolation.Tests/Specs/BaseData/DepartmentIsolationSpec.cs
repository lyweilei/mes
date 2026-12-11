using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>部门接口（BE-101）的跨租户用例：其他租户读不到、列不出、改不了、删不掉；编码与上级都只在本租户内解析。</summary>
public sealed class DepartmentIsolationSpec : TenantIsolationSpec
{
    private const string Departments = "/api/basedata/departments";
    private const string Department = "/api/basedata/departments/{id:guid}";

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
                HttpMethod.Post, Departments, new { code = UniqueCode(), name = "越权下级", parentId = created.Id }, cancellationToken);
            asParent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            // 编码唯一性按租户判定：其他租户可使用同一编码
            var sameCode = await CreateAsync(other, code, parentId: null, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotListed("GET", Departments, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(Departments, Marker: created.Code);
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
                new { code = created.Code, name = "改名", isEnabled = true, version = created.Version },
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
        var record = await client.PostAsync<JsonElement>(Departments, new { code, name = "部门-" + code, parentId }, cancellationToken);
        return new CreatedDepartment(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "D-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedDepartment(Guid Id, long Version, string Code);
}
