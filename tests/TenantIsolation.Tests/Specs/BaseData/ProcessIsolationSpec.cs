using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>工序接口（BE-209）的跨租户用例：其他租户读不到、查不到、候选里没有、导不出、改不了、删不掉；子表不能引用其他租户的用户 / 不良品项；编号在租户内唯一。</summary>
public sealed class ProcessIsolationSpec : TenantIsolationSpec
{
    private const string Processes = "/api/basedata/processes";
    private const string Process = "/api/basedata/processes/{id:guid}";
    private const string Query = "/api/basedata/processes/query";
    private const string Export = "/api/basedata/processes/export";
    private const string Lookup = "/api/basedata/processes/lookup";
    private const string UserLookup = "/api/basedata/processes/report-user-lookup";
    private const string DefectItems = "/api/basedata/defect-items";
    private const string Users = "/api/basedata/users";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Processes, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, cancellationToken);

            using var read = await other.SendAsync(HttpMethod.Get, $"{Processes}/{created.Id}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的工序不应被其他租户读到");

            var sameCode = await CreateAsync(other, code, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);

            // 子表不能引用其他租户的不良品项（对其他租户而言该记录不存在）
            var foreignDefect = await owner.PostAsync<JsonElement>(DefectItems, new { values = new { code = "D-" + code[^8..], name = "不良" } }, cancellationToken);
            using var response = await other.SendAsync(
                HttpMethod.Post,
                Processes,
                new { values = new { code = UniqueCode(), name = "越权引用", processingType = "self_made", defectItems = new[] { new { defectItemId = foreignDefect.GetProperty("id").GetGuid() } } } },
                cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "引用其他租户的不良品项应按不存在处理");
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
            theirs.GetProperty("total").GetInt32().ShouldBe(0, "候选项不应包含其他租户的工序");
        }),

        CrossTenantCase.Custom("GET", UserLookup, async (owner, other, cancellationToken) =>
        {
            var account = "u" + Guid.CreateVersion7().ToString("N")[^10..];
            await owner.PostAsync<JsonElement>(
                Users, new { values = new { account, name = "报工员" + account, phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) } }, cancellationToken);

            var mine = await owner.GetAsync<JsonElement>($"{UserLookup}?keyword={account}", cancellationToken);
            mine.GetProperty("total").GetInt32().ShouldBe(1);
            var theirs = await other.GetAsync<JsonElement>($"{UserLookup}?keyword={account}", cancellationToken);
            theirs.GetProperty("total").GetInt32().ShouldBe(0, "报工用户候选不应包含其他租户的用户");
        }),

        CrossTenantCase.Custom("POST", Export, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            var request = new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } };

            using var mine = await owner.SendAsync(HttpMethod.Post, Export, request, cancellationToken);
            using var theirs = await other.SendAsync(HttpMethod.Post, Export, request, cancellationToken);

            mine.StatusCode.ShouldBe(HttpStatusCode.OK);
            theirs.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await theirs.Content.ReadAsByteArrayAsync(cancellationToken)).Length
                .ShouldBeLessThan((await mine.Content.ReadAsByteArrayAsync(cancellationToken)).Length);
        }),

        CrossTenantCase.NotFound("GET", Process, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Processes}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Process, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                $"{Processes}/{created.Id}",
                new { version = created.Version, values = new { name = "改名" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Process, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Processes}/{created.Id}");
        }),
    ];

    private static async Task<CreatedProcess> CreateAsync(TenantClient owner, string code, CancellationToken cancellationToken)
    {
        var record = await owner.PostAsync<JsonElement>(
            Processes, new { values = new { code, name = "工序-" + code, processingType = "self_made" } }, cancellationToken);
        return new CreatedProcess(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "P-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedProcess(Guid Id, long Version, string Code);
}
