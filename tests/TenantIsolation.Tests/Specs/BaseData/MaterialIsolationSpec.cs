using System.Net;
using System.Text.Json;
using MiniExcelLib;
using MiniExcelLib.OpenXml;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>物料接口（BE-012、BE-010、BE-011）的跨租户用例：其他租户读不到、查不到、导不出、改不了、删不掉；编码在租户内唯一，不同租户可用同一编码。</summary>
public sealed class MaterialIsolationSpec : TenantIsolationSpec
{
    private const string Materials = "/api/basedata/materials";
    private const string Units = "/api/basedata/units";
    private const string Material = "/api/basedata/materials/{id:guid}";
    private const string Query = "/api/basedata/materials/query";
    private const string Export = "/api/basedata/materials/export";
    private const string Actions = "/api/basedata/materials/{id:guid}/actions";
    private const string Enable = "/api/basedata/materials/{id:guid}/enable";
    private const string Disable = "/api/basedata/materials/{id:guid}/disable";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Materials, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Materials}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的物料不应被其他租户读到");

            // 编码唯一性按租户判定：其他租户用同一编码可以新建，且不会看到或撞上本租户的物料
            var sameCode = await CreateAsync(other, code, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            // 按编码筛选，本租户的结果必定含该物料（不受分页影响）；其他租户同样的条件查不到
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } },
                Marker: created.Id.ToString());
        }),

        CrossTenantCase.Custom("POST", Export, async (owner, other, cancellationToken) =>
        {
            // xlsx 是压缩包，标记文本不会以明文出现在响应里，所以读回工作表比对：本租户导出含该物料，其他租户同样的条件只有表头
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            var request = new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } };

            var mine = await ExportRowsAsync(owner, request, cancellationToken);
            mine.ShouldContain(row => row.Contains(created.Code), "本租户导出应包含新建的物料");

            var theirs = await ExportRowsAsync(other, request, cancellationToken);
            theirs.Count.ShouldBe(1, "其他租户导出不应包含本租户的物料（只有表头行）");
            theirs.ShouldNotContain(row => row.Contains(created.Code));
        }),

        CrossTenantCase.NotFound("GET", Material, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Materials}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Material, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest(
                $"{Materials}/{created.Id}",
                new { version = created.Version, values = new { name = "改名" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("GET", Actions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Materials}/{created.Id}/actions", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("POST", Enable, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Materials}/{created.Id}/enable", new { version = created.Version }, Marker: created.Code);
        }),

        CrossTenantCase.NotFound("POST", Disable, async (owner, cancellationToken) =>
        {
            // 先启用，使「停用」在状态上合法；其他租户仍应得到 404 而不是状态机错误
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            var enabled = await owner.PostAsync<JsonElement>($"{Materials}/{created.Id}/enable", new { version = created.Version }, cancellationToken);
            return new CrossTenantRequest($"{Materials}/{created.Id}/disable", new { version = enabled.GetProperty("version").GetInt64() }, Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Material, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), cancellationToken);
            return new CrossTenantRequest($"{Materials}/{created.Id}");
        }),
    ];

    private static async Task<CreatedMaterial> CreateAsync(TenantClient owner, string code, CancellationToken cancellationToken)
    {
        var unit = await owner.PostAsync<JsonElement>(
            Units, new { values = new { code = "U" + code[^8..], name = "个", scale = 0, rounding = "half_up" } }, cancellationToken);
        var record = await owner.PostAsync<JsonElement>(
            Materials,
            new { values = new { code, name = "物料-" + code, materialType = "self_made", uomId = unit.GetProperty("id").GetGuid() } },
            cancellationToken);
        return new CreatedMaterial(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static async Task<List<string?[]>> ExportRowsAsync(TenantClient client, object request, CancellationToken cancellationToken)
    {
        using var response = await client.SendAsync(HttpMethod.Post, Export, request, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        return [.. MiniExcelV2.Importers.GetOpenXmlImporter()
            .Query(stream, false, null!, "A1", (OpenXmlConfiguration)null!, false)
            .Cast<IDictionary<string, object?>>()
            .Select(row => row.Values.Select(value => value?.ToString()).ToArray())];
    }

    private static string UniqueCode() => "M-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedMaterial(Guid Id, long Version, string Code);
}
