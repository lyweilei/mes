using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>计量单位接口（BE-113）的跨租户用例：其他租户读不到、列不出、改不了、删不掉；编码唯一性按租户判定。</summary>
public sealed class UnitIsolationSpec : TenantIsolationSpec
{
    private const string Units = "/api/basedata/units";
    private const string Unit = "/api/basedata/units/{id:guid}";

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

        CrossTenantCase.NotListed("GET", Units, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(Units, Marker: created.Code);
        }),

        CrossTenantCase.NotListed("GET", Units + "/lookup", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(Units + "/lookup", Marker: created.Code);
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
                new { code = created.Code, name = "改名", scale = 1, rounding = "up", version = created.Version },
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
        var record = await client.PostAsync<JsonElement>(Units, new { code, name = "单位-" + code, scale = 2, rounding = "half_up" }, cancellationToken);
        return new CreatedUnit(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "U" + Guid.CreateVersion7().ToString("N")[^12..];

    private sealed record CreatedUnit(Guid Id, long Version, string Code);
}
