using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>物料测试的公共数据：测试租户不经开通流程，没有预置单位，按需建一个「个」。</summary>
internal static class MaterialTestData
{
    private const string Units = "/api/basedata/units";
    private const string Materials = "/api/basedata/materials";

    /// <summary>
    /// 新建物料并按 <paramref name="status"/> 走状态机到目标状态（物料状态只读，创建时恒为草稿，ADR 0092）：
    /// <c>active</c> 经「启用」；<c>disabled</c> 经「启用」再「停用」；<c>draft</c> 不流转。返回物料 ID。
    /// </summary>
    public static async Task<Guid> CreateAsync(HttpClient client, string code, string name, string materialType, Guid uomId, CancellationToken cancellationToken, string status = "active", object? extra = null)
    {
        var values = new JsonObject { ["code"] = code, ["name"] = name, ["materialType"] = materialType, ["uomId"] = uomId };
        if (extra is not null)
        {
            foreach (var (key, value) in JsonSerializer.SerializeToNode(extra)!.AsObject())
            {
                values[key] = value?.DeepClone();
            }
        }

        using var response = await client.PostAsJsonAsync(Materials, new { values }, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        var created = (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!;
        var id = created["id"]!.GetValue<Guid>();
        if (status is "active" or "disabled")
        {
            await FireAsync(client, id, "enable", cancellationToken);
        }

        if (status == "disabled")
        {
            await FireAsync(client, id, "disable", cancellationToken);
        }

        return id;
    }

    /// <summary>对物料执行状态机动作（<c>enable</c> / <c>disable</c>），带上当前 version；返回更新后的记录。</summary>
    public static async Task<JsonObject> FireAsync(HttpClient client, Guid id, string action, CancellationToken cancellationToken)
    {
        var current = await client.GetFromJsonAsync<JsonObject>($"{Materials}/{id}", cancellationToken);
        using var response = await client.PostAsJsonAsync($"{Materials}/{id}/{action}", new { version = current!["version"]!.GetValue<long>() }, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(cancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!;
    }

    /// <summary>当前租户里编码为 <paramref name="code"/>（缺省 <c>PCS</c>）的单位 ID；没有就新建（启用，缺省精度 0）。</summary>
    public static async Task<Guid> UnitAsync(HttpClient client, CancellationToken cancellationToken, string code = "PCS", string name = "个", int scale = 0, string rounding = "half_up")
    {
        using var query = await client.PostAsJsonAsync(Units + "/query", new { filters = new[] { new { field = "code", @operator = "eq", value = code } } }, cancellationToken);
        query.EnsureSuccessStatusCode();
        var list = await query.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        if (list!["items"]!.AsArray().FirstOrDefault() is { } existing)
        {
            return existing["id"]!.GetValue<Guid>();
        }

        using var response = await client.PostAsJsonAsync(Units, new { values = new { code, name, scale, rounding } }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!["id"]!.GetValue<Guid>();
    }
}
