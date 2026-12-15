using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>不良品项接口（BE-208）的跨租户用例：其他租户读不到、查不到、候选里没有、导不出、改不了、删不掉；编号在租户内唯一，不同租户可用同一编号。</summary>
public sealed class DefectItemIsolationSpec : TenantIsolationSpec
{
    private const string Items = "/api/basedata/defect-items";
    private const string Item = "/api/basedata/defect-items/{id:guid}";
    private const string Query = "/api/basedata/defect-items/query";
    private const string Export = "/api/basedata/defect-items/export";
    private const string Lookup = "/api/basedata/defect-items/lookup";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Items, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Items}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的不良品项不应被其他租户读到");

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

        CrossTenantCase.Custom("GET", Lookup, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);

            var mine = await owner.GetAsync<JsonElement>($"{Lookup}?keyword={created.Code}", cancellationToken);
            mine.GetProperty("total").GetInt32().ShouldBe(1);

            var theirs = await other.GetAsync<JsonElement>($"{Lookup}?keyword={created.Code}", cancellationToken);
            theirs.GetProperty("total").GetInt32().ShouldBe(0, "候选项不应包含其他租户的不良品项");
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

        CrossTenantCase.NotFound("PUT", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                $"{Items}/{created.Id}",
                new { version = created.Version, values = new { name = "改名" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Items}/{created.Id}");
        }),
    ];

    private static async Task<CreatedItem> CreateAsync(TenantClient owner, string code, CancellationToken cancellationToken)
    {
        var record = await owner.PostAsync<JsonElement>(Items, new { values = new { code, name = "不良-" + code } }, cancellationToken);
        return new CreatedItem(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "D-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedItem(Guid Id, long Version, string Code);
}
