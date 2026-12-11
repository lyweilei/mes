using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>物料分类接口（BE-114）的跨租户用例：其他租户读不到、列不出、改不了、删不掉；编码与上级都只在本租户内解析。</summary>
public sealed class MaterialCategoryIsolationSpec : TenantIsolationSpec
{
    private const string Categories = "/api/basedata/material-categories";
    private const string Category = "/api/basedata/material-categories/{id:guid}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Categories, async (owner, other, cancellationToken) =>
        {
            var code = UniqueCode();
            var created = await CreateAsync(owner, code, parentId: null, cancellationToken);

            using var read = await other.SendAsync(HttpMethod.Get, $"{Categories}/{created.Id}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);

            // 其他租户不能把本租户的分类当作上级（按「不存在」处理）
            using var asParent = await other.SendAsync(
                HttpMethod.Post, Categories, new { code = UniqueCode(), name = "越权子类", parentId = created.Id }, cancellationToken);
            asParent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            // 编码唯一性按租户判定：其他租户可使用同一编码
            var sameCode = await CreateAsync(other, code, parentId: null, cancellationToken);
            sameCode.Id.ShouldNotBe(created.Id);
        }),

        CrossTenantCase.NotListed("GET", Categories, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(Categories, Marker: created.Code);
        }),

        CrossTenantCase.NotListed("GET", Categories + "/lookup", async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(Categories + "/lookup", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("GET", Category, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest($"{Categories}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Category, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest(
                $"{Categories}/{created.Id}",
                new { code = created.Code, name = "改名", version = created.Version },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Category, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, UniqueCode(), parentId: null, cancellationToken);
            return new CrossTenantRequest($"{Categories}/{created.Id}");
        }),
    ];

    private static async Task<CreatedCategory> CreateAsync(TenantClient client, string code, Guid? parentId, CancellationToken cancellationToken)
    {
        var record = await client.PostAsync<JsonElement>(Categories, new { code, name = "分类-" + code, parentId }, cancellationToken);
        return new CreatedCategory(record.GetProperty("id").GetGuid(), record.GetProperty("version").GetInt64(), code);
    }

    private static string UniqueCode() => "C-" + Guid.CreateVersion7().ToString("N")[^20..];

    private sealed record CreatedCategory(Guid Id, long Version, string Code);
}
