using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>编码规则接口（BE-107）的跨租户用例：规则与流水计数只属于所在租户。</summary>
public sealed class NumberingIsolationSpec : TenantIsolationSpec
{
    private const string Objects = "/api/kernel/numbering/objects";
    private const string Object = "/api/kernel/numbering/objects/{objectCode}";
    private const string Material = "basedata.material";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("PUT", Object + "/rule", async (owner, other, cancellationToken) =>
        {
            var prefix = UniquePrefix();
            await SaveAsync(owner, prefix, cancellationToken);

            var seen = await other.Http.GetStringAsync(new Uri($"{Objects}/{Material}", UriKind.Relative), cancellationToken);
            seen.ShouldNotContain(prefix, Case.Insensitive, "本租户保存的编码规则不应被其他租户读到");
            var other404 = await other.Http.GetFromJsonAsync<JsonObject>(new Uri($"{Objects}/{Material}", UriKind.Relative), cancellationToken);
            other404!["isConfigured"]!.GetValue<bool>().ShouldBeFalse("其他租户看到的仍是默认规则");
        }),

        CrossTenantCase.NotListed("GET", Objects, async (owner, cancellationToken) =>
        {
            var prefix = UniquePrefix();
            await SaveAsync(owner, prefix, cancellationToken);
            return new CrossTenantRequest(Objects, Marker: prefix);
        }),

        CrossTenantCase.Custom("GET", Object, async (owner, other, cancellationToken) =>
        {
            var prefix = UniquePrefix();
            await SaveAsync(owner, prefix, cancellationToken);

            var seen = await other.Http.GetStringAsync(new Uri($"{Objects}/{Material}", UriKind.Relative), cancellationToken);
            seen.ShouldNotContain(prefix, Case.Insensitive);
        }),

        CrossTenantCase.Custom("POST", Object + "/preview", async (owner, other, cancellationToken) =>
        {
            // 本租户的流水不影响其他租户：owner 保存规则、预览得到的编号之后，other 预览同一规则仍从起始值开始
            var prefix = UniquePrefix();
            await SaveAsync(owner, prefix, cancellationToken);
            var body = new { segments = new object[] { new { kind = "prefix", text = prefix }, new { kind = "serial", length = 4 } } };

            using var mine = await owner.Http.PostAsJsonAsync(new Uri($"{Objects}/{Material}/preview", UriKind.Relative), body, cancellationToken);
            using var theirs = await other.Http.PostAsJsonAsync(new Uri($"{Objects}/{Material}/preview", UriKind.Relative), body, cancellationToken);
            mine.StatusCode.ShouldBe(HttpStatusCode.OK);
            theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await theirs.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!["code"]!.GetValue<string>().ShouldBe(prefix + "0001");
        }),
    ];

    private static string UniquePrefix() => "T" + Guid.CreateVersion7().ToString("N")[^10..].ToUpperInvariant();

    private static async Task SaveAsync(TenantClient client, string prefix, CancellationToken cancellationToken)
    {
        using var response = await client.Http.PutAsJsonAsync(
            new Uri($"{Objects}/{Material}/rule", UriKind.Relative),
            new { mode = "auto", segments = new object[] { new { kind = "prefix", text = prefix }, new { kind = "serial", length = 4 } } },
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
