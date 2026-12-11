using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>列表视图接口（BE-112）的跨租户用例：其他租户看不到、改不了、删不掉本租户的视图，视图名称只在本租户内判重。</summary>
public sealed class ListViewIsolationSpec : TenantIsolationSpec
{
    private const string Views = "/api/kernel/list-views/{objectCode}";
    private const string View = "/api/kernel/list-views/{objectCode}/{id:guid}";
    private const string Material = "/api/kernel/list-views/basedata.material";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", Views + "/", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest(Material, Marker: created.Name);
        }),

        CrossTenantCase.Custom("POST", Views + "/", async (owner, other, cancellationToken) =>
        {
            var name = UniqueName();
            var created = await CreateAsync(owner, name, cancellationToken);

            // 其他租户读不到，名称重复只在租户内判定
            using var read = await other.SendAsync(HttpMethod.Get, Material, null, cancellationToken);
            (await read.Content.ReadAsStringAsync(cancellationToken)).ShouldNotContain(name);
            var same = await CreateAsync(other, name, cancellationToken);
            same.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotFound("PUT", View, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest(
                $"{Material}/{created.Id}",
                new { version = created.Version, name = "改名", columns = new[] { new { key = "code" } } },
                Marker: created.Name);
        }),

        CrossTenantCase.NotFound("DELETE", View, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"{Material}/{created.Id}");
        }),
    ];

    private static string UniqueName() => "视图" + Guid.CreateVersion7().ToString("N")[^12..];

    private static async Task<(Guid Id, string Name, long Version)> CreateAsync(TenantClient client, string name, CancellationToken cancellationToken)
    {
        var record = await client.PostAsync<JsonElement>(Material, new { scope = "personal", name, columns = new[] { new { key = "code" } } }, cancellationToken);
        return (record.GetProperty("id").GetGuid(), name, record.GetProperty("version").GetInt64());
    }
}
