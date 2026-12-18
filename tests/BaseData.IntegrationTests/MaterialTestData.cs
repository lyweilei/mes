using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>物料测试的公共数据：测试租户不经开通流程，没有预置单位，按需建一个「个」。</summary>
internal static class MaterialTestData
{
    private const string Units = "/api/basedata/units";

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
