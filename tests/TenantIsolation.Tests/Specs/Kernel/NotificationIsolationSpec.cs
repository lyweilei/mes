using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>消息中心接口（BE-203）的跨租户用例：消息只属于所在租户的接收人；同租户的其他用户也读不到、改不了。</summary>
public sealed class NotificationIsolationSpec : TenantIsolationSpec
{
    private const string Messages = "/api/kernel/messages";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", "/api/probe/notify", async (owner, other, cancellationToken) =>
        {
            var id = await NotifyAsync(owner, cancellationToken);

            var theirs = await other.Http.GetStringAsync(new Uri(Messages, UriKind.Relative), cancellationToken);
            theirs.ShouldNotContain(id.ToString());
            (await other.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(0);
        }),

        CrossTenantCase.NotListed("GET", Messages + "/", async (owner, cancellationToken) =>
        {
            var id = await NotifyAsync(owner, cancellationToken);
            return new CrossTenantRequest(Messages + "/", Marker: id.ToString());
        }),

        CrossTenantCase.Custom("GET", Messages + "/unread-count", async (owner, other, cancellationToken) =>
        {
            await NotifyAsync(owner, cancellationToken);

            (await owner.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(1);
            (await other.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(0);
        }),

        CrossTenantCase.NotFound("POST", Messages + "/{id:guid}/read", async (owner, cancellationToken) =>
        {
            var id = await NotifyAsync(owner, cancellationToken);
            return new CrossTenantRequest($"{Messages}/{id}/read");
        }),

        CrossTenantCase.Custom("POST", Messages + "/read-all", async (owner, other, cancellationToken) =>
        {
            await NotifyAsync(owner, cancellationToken);
            await NotifyAsync(other, cancellationToken);

            using var response = await other.SendAsync(HttpMethod.Post, Messages + "/read-all", null, cancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

            (await other.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(0);
            (await owner.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(1, "其他租户的全部已读不能影响本租户");
        }),
    ];

    /// <summary>探针给当前用户发一条消息，返回它的 ID。</summary>
    private static async Task<Guid> NotifyAsync(TenantClient client, CancellationToken cancellationToken)
    {
        await client.PostAsync<JsonElement>("/api/probe/notify", new { }, cancellationToken);
        var list = await client.GetAsync<JsonElement>($"{Messages}/?unreadOnly=true&limit=1", cancellationToken);
        return list[0].GetProperty("id").GetGuid();
    }
}
