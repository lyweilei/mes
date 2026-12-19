using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>BOM 接口（BE-211）的跨租户用例：其他租户读不到、查不到、展开 / 反查不到，也改不了、删不掉、提交不了。</summary>
public sealed class BomIsolationSpec : TenantIsolationSpec
{
    private const string Boms = "/api/basedata/boms";
    private const string Units = "/api/basedata/units";
    private const string Materials = "/api/basedata/materials";
    private const string Item = "/api/basedata/boms/{id:guid}";
    private const string Query = "/api/basedata/boms/query";
    private const string Actions = "/api/basedata/boms/{id:guid}/actions";
    private const string Expand = "/api/basedata/boms/{id:guid}/expand";
    private const string WhereUsed = "/api/basedata/boms/where-used/{materialId:guid}";
    private const string Submit = "/api/basedata/boms/{id:guid}/submit";
    private const string Deactivate = "/api/basedata/boms/{id:guid}/deactivate";
    private const string Versions = "/api/basedata/boms/{id:guid}/versions";
    private const string MaterialLookup = "/api/basedata/materials/lookup";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Boms, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Boms}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的 BOM 不应被其他租户读到");

            // 其他租户引用本租户的物料（父项 / 子项）建 BOM：物料对它不存在，按校验失败处理
            using var foreign = await other.SendAsync(
                HttpMethod.Post,
                Boms,
                new { values = new { code = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..], parentMaterialId = created.ParentId, lines = new[] { new { childMaterialId = created.ChildId, qty = "1" } } } },
                cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } },
                Marker: created.Id.ToString());
        }),

        CrossTenantCase.NotListed("GET", MaterialLookup, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(MaterialLookup, Marker: created.ParentCode);
        }),

        CrossTenantCase.NotFound("GET", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("GET", Actions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/{created.Id}/actions");
        }),

        CrossTenantCase.NotFound("GET", Expand, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/{created.Id}/expand", Marker: created.ChildCode);
        }),

        CrossTenantCase.NotFound("GET", WhereUsed, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/where-used/{created.ChildId}", Marker: created.ParentCode);
        }),

        CrossTenantCase.NotFound("PUT", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(
                $"{Boms}/{created.Id}",
                new { version = created.Version, values = new { remark = "改备注" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/{created.Id}");
        }),

        CrossTenantCase.NotFound("POST", Submit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Boms}/{created.Id}/submit", new { });
        }),

        CrossTenantCase.NotFound("POST", Deactivate, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Boms}/{created.Id}/deactivate", new { });
        }),

        CrossTenantCase.NotFound("POST", Versions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Boms}/{created.Id}/versions", new { });
        }),
    ];

    /// <summary>建一个 BOM；<paramref name="activate"/> 为真时提交使其生效（测试租户没有审批流），用于需要已生效 BOM 的接口。</summary>
    private static async Task<CreatedBom> CreateAsync(TenantClient owner, CancellationToken cancellationToken, bool activate = false)
    {
        var suffix = Guid.CreateVersion7().ToString("N")[^10..];
        var unit = await owner.PostAsync<JsonElement>(Units, new { values = new { code = "U" + suffix, name = "个", scale = 0, rounding = "half_up" } }, cancellationToken);
        var uomId = unit.GetProperty("id").GetGuid();
        var parentCode = "P-" + suffix;
        var childCode = "C-" + suffix;
        var parent = await owner.PostAsync<JsonElement>(Materials, new { values = new { code = parentCode, name = "成品-" + suffix, materialType = "self_made", uomId } }, cancellationToken);
        var child = await owner.PostAsync<JsonElement>(Materials, new { values = new { code = childCode, name = "子件-" + suffix, materialType = "purchased", uomId } }, cancellationToken);
        await EnableMaterialAsync(owner, parent, cancellationToken);
        await EnableMaterialAsync(owner, child, cancellationToken);
        var (parentId, childId) = (parent.GetProperty("id").GetGuid(), child.GetProperty("id").GetGuid());

        var code = "BOM-" + suffix;
        using var response = await owner.SendAsync(
            HttpMethod.Post,
            Boms,
            new { values = new { code, parentMaterialId = parentId, lines = new[] { new { childMaterialId = childId, qty = "2" } } } },
            cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        var bom = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var id = bom.GetProperty("id").GetGuid();
        var version = bom.GetProperty("version").GetInt64();
        if (activate)
        {
            using var submit = await owner.SendAsync(HttpMethod.Post, $"{Boms}/{id}/submit", new { }, cancellationToken);
            submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync(cancellationToken));
        }

        return new CreatedBom(id, version, code, parentId, parentCode, childId, childCode);
    }

    /// <summary>物料状态只经状态机流转：创建后用「启用」置为启用（ADR 0092）。</summary>
    private static async Task EnableMaterialAsync(TenantClient owner, JsonElement material, CancellationToken cancellationToken) =>
        await owner.PostAsync<JsonElement>($"{Materials}/{material.GetProperty("id").GetGuid()}/enable", new { version = material.GetProperty("version").GetInt64() }, cancellationToken);

    private sealed record CreatedBom(Guid Id, long Version, string Code, Guid ParentId, string ParentCode, Guid ChildId, string ChildCode);
}
