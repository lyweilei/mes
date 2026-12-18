using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Sample;

/// <summary>样例单据接口（BE-408）的跨租户用例：其他租户读不到、查不到、导不出、改不了、删不掉、流转不了；编号在租户内唯一，不同租户可用同一编号。</summary>
public sealed class VoucherIsolationSpec : TenantIsolationSpec
{
    private const string Items = "/api/sample/vouchers";
    private const string Item = "/api/sample/vouchers/{id:guid}";
    private const string Query = "/api/sample/vouchers/query";
    private const string Export = "/api/sample/vouchers/export";
    private const string Actions = "/api/sample/vouchers/{id:guid}/actions";
    private const string Submit = "/api/sample/vouchers/{id:guid}/submit";
    private const string Complete = "/api/sample/vouchers/{id:guid}/complete";
    private const string Cancel = "/api/sample/vouchers/{id:guid}/cancel";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Items, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Items}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的单据不应被其他租户读到");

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

        CrossTenantCase.NotFound("GET", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("GET", Actions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}/actions");
        }),

        CrossTenantCase.NotFound("PUT", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                $"{Items}/{created.Id}",
                new { version = created.Version, values = new { title = "改名" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}");
        }),

        CrossTenantCase.NotFound("POST", Submit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}/submit", new { version = created.Version });
        }),

        CrossTenantCase.NotFound("POST", Complete, async (owner, cancellationToken) =>
        {
            // 正向对照要求本租户能成功：完成只能从「已提交」发起，先提交
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            var submitted = await owner.PostAsync<JsonElement>($"{Items}/{created.Id}/submit", new { version = created.Version }, cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}/complete", new { version = submitted.GetProperty("version").GetInt64() });
        }),

        CrossTenantCase.NotFound("POST", Cancel, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}/cancel", new { version = created.Version });
        }),
    ];

    private static async Task<CreatedItem> CreateAsync(TenantClient owner, string code, CancellationToken cancellationToken)
    {
        var record = await owner.PostAsync<JsonElement>(Items, new { values = new { code, title = "单据-" + code } }, cancellationToken);
        return new CreatedItem(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "V-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedItem(Guid Id, long Version, string Code);
}
