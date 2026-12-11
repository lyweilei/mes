using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>物料测试的公共数据：测试租户不经开通流程，没有预置单位，按需建一个「个」。</summary>
internal static class MaterialTestData
{
    private const string Units = "/api/basedata/units";

    /// <summary>当前租户里编码为 <c>PCS</c> 的单位 ID；没有就新建（启用，精度 0）。</summary>
    public static async Task<Guid> UnitAsync(HttpClient client, CancellationToken cancellationToken, string code = "PCS", string name = "个")
    {
        var list = await client.GetFromJsonAsync<JsonObject>(Units, cancellationToken);
        var existing = list!["items"]!.AsArray().FirstOrDefault(item => item!["code"]!.GetValue<string>() == code);
        if (existing is not null)
        {
            return existing["id"]!.GetValue<Guid>();
        }

        using var response = await client.PostAsJsonAsync(Units, new { code, name, scale = 0, rounding = "half_up" }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!["id"]!.GetValue<Guid>();
    }
}
