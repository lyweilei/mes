using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.BaseData;

/// <summary>工艺路线接口（BE-210）的跨租户用例：其他租户读不到、查不到，也改不了、删不掉、提交不了；引用别的租户的物料 / 工序按「不存在」处理。</summary>
public sealed class RoutingIsolationSpec : TenantIsolationSpec
{
    private const string Routings = "/api/basedata/routings";
    private const string Units = "/api/basedata/units";
    private const string Materials = "/api/basedata/materials";
    private const string Processes = "/api/basedata/processes";
    private const string Item = "/api/basedata/routings/{id:guid}";
    private const string Query = "/api/basedata/routings/query";
    private const string Actions = "/api/basedata/routings/{id:guid}/actions";
    private const string ActiveByMaterial = "/api/basedata/routings/active-by-material/{materialId:guid}";
    private const string Submit = "/api/basedata/routings/{id:guid}/submit";
    private const string Deactivate = "/api/basedata/routings/{id:guid}/deactivate";
    private const string Versions = "/api/basedata/routings/{id:guid}/versions";
    private const string Lookup = "/api/basedata/routings/lookup";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", Routings, async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Get, $"{Routings}/{created.Id}", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "本租户新建的工艺路线不应被其他租户读到");

            // 其他租户引用本租户的物料 / 工序建路线：它们对其他租户不存在，按校验失败处理
            using var foreign = await other.SendAsync(
                HttpMethod.Post,
                Routings,
                new
                {
                    values = new
                    {
                        code = "RT-" + Guid.CreateVersion7().ToString("N")[^12..],
                        name = "借用",
                        materials = new[] { new { materialId = created.MaterialId } },
                        steps = new[] { new { processId = created.ProcessId, unitHours = "1" } },
                    },
                },
                cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }),

        CrossTenantCase.NotListed("GET", Lookup, async (owner, cancellationToken) =>
        {
            // 候选项只含已生效的路线：生效后本租户查得到，其他租户同样的查询里不出现
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest(Lookup + "?keyword=" + created.Code, Marker: created.Code);
        }),

        CrossTenantCase.NotListed("POST", Query, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(
                Query,
                new { filters = new[] { new { field = "code", @operator = "eq", value = created.Code } } },
                Marker: created.Id.ToString());
        }),

        CrossTenantCase.NotFound("GET", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Routings}/{created.Id}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("GET", Actions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Routings}/{created.Id}/actions");
        }),

        CrossTenantCase.NotFound("GET", ActiveByMaterial, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Routings}/active-by-material/{created.MaterialId}", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("PUT", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest(
                $"{Routings}/{created.Id}",
                new { version = created.Version, values = new { remark = "改备注" } },
                Marker: created.Code);
        }),

        CrossTenantCase.NotFound("DELETE", Item, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Routings}/{created.Id}");
        }),

        CrossTenantCase.NotFound("POST", Submit, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Routings}/{created.Id}/submit", new { });
        }),

        CrossTenantCase.NotFound("POST", Deactivate, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Routings}/{created.Id}/deactivate", new { });
        }),

        CrossTenantCase.NotFound("GET", Versions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Routings}/{created.Id}/versions", Marker: created.Code);
        }),

        CrossTenantCase.NotFound("POST", Versions, async (owner, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken, activate: true);
            return new CrossTenantRequest($"{Routings}/{created.Id}/versions", new { });
        }),
    ];

    /// <summary>建一条工艺路线；<paramref name="activate"/> 为真时提交使其生效（测试租户没有审批流），用于需要已生效路线的接口。</summary>
    private static async Task<CreatedRouting> CreateAsync(TenantClient owner, CancellationToken cancellationToken, bool activate = false)
    {
        var suffix = Guid.CreateVersion7().ToString("N")[^10..];
        var unit = await owner.PostAsync<JsonElement>(Units, new { values = new { code = "U" + suffix, name = "个", scale = 0, rounding = "half_up" } }, cancellationToken);
        var material = await owner.PostAsync<JsonElement>(Materials, new { values = new { code = "P-" + suffix, name = "成品-" + suffix, materialType = "self_made", uomId = unit.GetProperty("id").GetGuid() } }, cancellationToken);
        await EnableMaterialAsync(owner, material, cancellationToken);
        var process = await owner.PostAsync<JsonElement>(Processes, new { values = new { code = "OP-" + suffix, name = "车削-" + suffix, processingType = "self_made" } }, cancellationToken);
        var (materialId, processId) = (material.GetProperty("id").GetGuid(), process.GetProperty("id").GetGuid());

        var code = "RT-" + suffix;
        using var response = await owner.SendAsync(
            HttpMethod.Post,
            Routings,
            new
            {
                values = new
                {
                    code,
                    name = "路线-" + suffix,
                    materials = new[] { new { materialId } },
                    steps = new[] { new { processId, setupHours = "2", unitHours = "1", standardBatch = "2" } },
                },
            },
            cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        var routing = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var id = routing.GetProperty("id").GetGuid();
        var version = routing.GetProperty("version").GetInt64();
        if (activate)
        {
            using var submit = await owner.SendAsync(HttpMethod.Post, $"{Routings}/{id}/submit", new { }, cancellationToken);
            submit.StatusCode.ShouldBe(HttpStatusCode.OK, await submit.Content.ReadAsStringAsync(cancellationToken));
        }

        return new CreatedRouting(id, version, code, materialId, processId);
    }

    /// <summary>物料状态只经状态机流转：创建后用「启用」置为启用（ADR 0092）。</summary>
    private static async Task EnableMaterialAsync(TenantClient owner, JsonElement material, CancellationToken cancellationToken) =>
        await owner.PostAsync<JsonElement>($"{Materials}/{material.GetProperty("id").GetGuid()}/enable", new { version = material.GetProperty("version").GetInt64() }, cancellationToken);

    private sealed record CreatedRouting(Guid Id, long Version, string Code, Guid MaterialId, Guid ProcessId);
}
