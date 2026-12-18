using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests.Idempotency;

/// <summary>
/// 幂等键按租户隔离（BE-014，ADR 0018；docs/standards/01 §5「缓存 key 必须带租户」）：两个租户的同一用户 ID 用同一个
/// <c>X-Request-Id</c> 提交同一请求，各自执行，谁也拿不到对方保存的响应。
/// </summary>
public class IdempotencyIsolationTests(IsolationHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameUserAndRequestId_InTwoTenants_AreExecutedSeparately()
    {
        var userId = Guid.CreateVersion7();
        using var owner = fixture.CreateClient(Guid.CreateVersion7(), userId);
        using var other = fixture.CreateClient(Guid.CreateVersion7(), userId);
        var requestId = Guid.CreateVersion7().ToString();
        var code = "M-" + Guid.CreateVersion7().ToString("N")[^20..];
        var ownerBody = await BodyAsync(owner.Http, code);
        var otherBody = await BodyAsync(other.Http, code);

        using var ownerFirst = await PostAsync(owner.Http, ownerBody, requestId);
        using var otherFirst = await PostAsync(other.Http, otherBody, requestId);
        using var ownerRetry = await PostAsync(owner.Http, ownerBody, requestId);

        ownerFirst.StatusCode.ShouldBe(HttpStatusCode.Created);
        otherFirst.StatusCode.ShouldBe(HttpStatusCode.Created);
        otherFirst.Headers.Contains("Idempotent-Replayed").ShouldBeFalse("其他租户的同一请求标识不能重放本租户的响应");
        var ownerId = await IdOfAsync(ownerFirst);
        (await IdOfAsync(otherFirst)).ShouldNotBe(ownerId);

        ownerRetry.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await IdOfAsync(ownerRetry)).ShouldBe(ownerId);
    }

    /// <summary>物料引用租户自己的计量单位：每个租户先建一个单位，再构造请求体。</summary>
    private static async Task<object> BodyAsync(HttpClient client, string code)
    {
        using var unit = await client.PostAsJsonAsync("/api/basedata/units", new { values = new { code = "PCS", name = "个", scale = 0, rounding = "half_up" } }, CancellationToken);
        unit.EnsureSuccessStatusCode();
        var uomId = (await unit.Content.ReadFromJsonAsync<JsonElement>(CancellationToken)).GetProperty("id").GetGuid();
        return new { values = new { code, name = "物料-" + code, materialType = "self_made", uomId } };
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Materials, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Request-Id", requestId);
        return await client.SendAsync(request, CancellationToken);
    }

    private static async Task<Guid> IdOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken)).GetProperty("id").GetGuid();
}
