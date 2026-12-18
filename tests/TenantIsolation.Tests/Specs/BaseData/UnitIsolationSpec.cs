using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>计量单位接口（BE-113）的跨租户用例：其他租户读不到、查不到、候选里没有、导不出、改不了、删不掉；编码唯一性按租户判定。</summary>
public sealed class UnitIsolationSpec : TenantIsolationSpec
{
    private const string Units = "/api/basedata/units";
    private const string Unit = "/api/basedata/units/{id:guid}";
    private const string Query = "/api/basedata/units/query";
    private const string Export = "/api/basedata/units/export";
    private const string Lookup = "/api/basedata/units/lookup";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Units, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, cancellationToken);

            using var read = await other.SendAsync(HttpMethod.Get, $"{Units}/{created.Id}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);

            var sameCode = await CreateAsync(other, code, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } },
                Marker: created.Id.ToString());
        }),

        CrossTenantCase.NotListed("GET", Lookup, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(Lookup, Marker: created.Code);
        }),

        CrossTenantCase.Custom("POST", Export, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            var request = new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } };

            using var mine = await owner.SendAsync(HttpMethod.Post, Export, request, cancellationToken);
            using var theirs = await other.SendAsync(HttpMethod.Post, Export, request, cancellationToken);

            mine.StatusCode.ShouldBe(HttpStatusCode.OK);
            theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
            // 其他租户的导出里只有表头，文件明显小于含数据行的本租户导出
            (await theirs.Content.ReadAsByteArrayAsync(cancellationToken)).Length
                .ShouldBeLessThan((await mine.Content.ReadAsByteArrayAsync(cancellationToken)).Length);
        }),

        CrossTenantCase.NotFound("GET", Unit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Units}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Unit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                $"{Units}/{created.Id}",
                new { version = created.Version, values = new { name = "改名", scale = 1, rounding = "up" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Unit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Units}/{created.Id}");
        }),
    ];

    private static async Task<CreatedUnit> CreateAsync(TenantClient client, string code, CancellationToken cancellationToken)
    {
        var record = await client.PostAsync<JsonElement>(Units, new { values = new { code, name = "单位-" + code, scale = 2, rounding = "half_up" } }, cancellationToken);
        return new CreatedUnit(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "U" + Guid.CreateVersion7().ToString("N")[^12..];

    private sealed record CreatedUnit(Guid Id, long Version, string Code);
}
