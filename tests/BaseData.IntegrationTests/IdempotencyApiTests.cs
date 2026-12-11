using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace BaseData.IntegrationTests;

/// <summary>
/// 写接口的幂等与乐观并发在真实宿主上的表现（BE-014，ADR 0018）：带同一 <c>X-Request-Id</c> 的重复请求重放首次响应、只执行一次；
/// 同一标识用于不同内容返回 422；版本过期仍返回 409。每个用例用新租户。
/// </summary>
public class IdempotencyApiTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";
    private const string RequestIdHeader = "X-Request-Id";
    private const string ReplayedHeader = "Idempotent-Replayed";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_RepeatedWithSameRequestId_ReplaysFirstResponseAndCreatesOnce()
    {
        using var client = fixture.CreateClient();
        var requestId = NewRequestId();
        var body = await MaterialAsync(client, "M-IDEM-1");

        using var first = await SendAsync(client, HttpMethod.Post, Materials, body, requestId);
        using var second = await SendAsync(client, HttpMethod.Post, Materials, body, requestId);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        first.Headers.Contains(ReplayedHeader).ShouldBeFalse();
        second.StatusCode.ShouldBe(HttpStatusCode.Created, "重复提交不应再次执行（否则是 422 编码重复）");
        second.Headers.GetValues(ReplayedHeader).ShouldBe(["true"]);
        second.Headers.Location.ShouldBe(first.Headers.Location);
        second.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await second.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        (await CountMaterialsAsync("M-IDEM-1")).ShouldBe(1);
    }

    [Fact]
    public async Task SameRequestId_WithDifferentBody_Returns422IdReused()
    {
        using var client = fixture.CreateClient();
        var requestId = NewRequestId();
        using var first = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, "M-IDEM-2"), requestId);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var second = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, "M-IDEM-3"), requestId);

        await ShouldBeProblemAsync(second, HttpStatusCode.UnprocessableEntity, "common.request.id_reused");
        (await CountMaterialsAsync("M-IDEM-3")).ShouldBe(0);
    }

    [Fact]
    public async Task SameRequestId_FromAnotherUser_IsExecutedSeparately()
    {
        var tenantId = Guid.CreateVersion7();
        using var alice = fixture.CreateClient(tenantId);
        using var bob = fixture.CreateClient(tenantId);
        var requestId = NewRequestId();
        using var first = await SendAsync(alice, HttpMethod.Post, Materials, await MaterialAsync(alice, "M-IDEM-4"), requestId);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        // 另一个用户拿不到别人的响应：请求照常执行，于是撞上编码唯一
        using var second = await SendAsync(bob, HttpMethod.Post, Materials, await MaterialAsync(bob, "M-IDEM-4"), requestId);

        await ShouldBeProblemAsync(second, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    [Fact]
    public async Task Update_RetryReplaysSuccess_WhileNewRequestWithStaleVersionGets409()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-IDEM-5");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        var update = new { version, values = new { name = "改名" } };
        var requestId = NewRequestId();

        using var first = await SendAsync(client, HttpMethod.Put, $"{Materials}/{id}", update, requestId);
        using var retry = await SendAsync(client, HttpMethod.Put, $"{Materials}/{id}", update, requestId);
        using var stale = await SendAsync(client, HttpMethod.Put, $"{Materials}/{id}", update, NewRequestId());

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK, "弱网重试复用同一标识：拿到首次的成功结果，而不是版本冲突");
        retry.Headers.GetValues(ReplayedHeader).ShouldBe(["true"]);
        (await retry.Content.ReadAsStringAsync(CancellationToken)).ShouldBe(await first.Content.ReadAsStringAsync(CancellationToken));
        await ShouldBeProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Update_VersionOutOfXminRange_Returns409()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-IDEM-6");

        using var response = await SendAsync(
            client, HttpMethod.Put, $"{Materials}/{created["id"]}", new { version = (long)uint.MaxValue + 1, values = new { name = "x" } }, NewRequestId());

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Delete_RetryReplays204_WhileNewRequestGets404()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "M-IDEM-7");
        var item = $"{Materials}/{created["id"]}";
        var requestId = NewRequestId();

        using var first = await SendAsync(client, HttpMethod.Delete, item, null, requestId);
        using var retry = await SendAsync(client, HttpMethod.Delete, item, null, requestId);
        using var again = await SendAsync(client, HttpMethod.Delete, item, null, NewRequestId());

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        retry.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        retry.Headers.GetValues(ReplayedHeader).ShouldBe(["true"]);
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CustomField_Create_RepeatedWithSameRequestId_Replays()
    {
        using var client = fixture.CreateClient();
        var body = new { code = "batch_no", type = "text", name = "批次号" };
        var requestId = NewRequestId();

        using var first = await SendAsync(client, HttpMethod.Post, Fields, body, requestId);
        using var retry = await SendAsync(client, HttpMethod.Post, Fields, body, requestId);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created, "重复提交不应再次执行（否则是 422 字段编码重复）");
        retry.Headers.GetValues(ReplayedHeader).ShouldBe(["true"]);
    }

    [Fact]
    public async Task InvalidRequestId_Returns400()
    {
        using var client = fixture.CreateClient();

        using var response = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, "M-IDEM-8"), "has space");

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "common.request.invalid");
        (await CountMaterialsAsync("M-IDEM-8")).ShouldBe(0);
    }

    [Fact]
    public async Task WithoutRequestId_WritesAreNotDeduplicated()
    {
        using var client = fixture.CreateClient();

        using var first = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, "M-IDEM-9"), requestId: null);
        using var second = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, "M-IDEM-9"), requestId: null);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        await ShouldBeProblemAsync(second, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    private static string NewRequestId() => Guid.CreateVersion7().ToString();

    private static async Task<object> MaterialAsync(HttpClient client, string code) =>
        new { values = new { code, name = "物料-" + code, materialType = "self_made", uomId = await MaterialTestData.UnitAsync(client, TestContext.Current.CancellationToken) } };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body, string? requestId)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        if (requestId is not null)
        {
            request.Headers.TryAddWithoutValidation(RequestIdHeader, requestId);
        }

        return await client.SendAsync(request, CancellationToken);
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code)
    {
        using var response = await SendAsync(client, HttpMethod.Post, Materials, await MaterialAsync(client, code), NewRequestId());
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken)).ShouldNotBeNull();
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe(code, body);
    }

    /// <summary>以超级用户直接计数（绕过 RLS）。编码在各用例中唯一。</summary>
    private async Task<long> CountMaterialsAsync(string code)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM basedata.material WHERE code = @code", connection);
        command.Parameters.AddWithValue("code", code);
        return (long)(await command.ExecuteScalarAsync(CancellationToken))!;
    }
}
