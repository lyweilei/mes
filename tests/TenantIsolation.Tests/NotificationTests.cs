using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>消息中心与实时推送（BE-203）：分组带租户前缀、服务端加组，推送只到接收人；已读与分页。</summary>
public class NotificationTests(IsolationHostFixture fixture)
{
    private const string Messages = "/api/kernel/messages";

    [Fact]
    public async Task Push_ReachesOnlyTheRecipientsOwnConnections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        var userA = Guid.CreateVersion7();
        var colleague = Guid.CreateVersion7();
        var userB = Guid.CreateVersion7();

        await using var mine = await ListenAsync(tenantA, userA, cancellationToken);
        await using var sameTenantOther = await ListenAsync(tenantA, colleague, cancellationToken);
        await using var otherTenant = await ListenAsync(tenantB, userB, cancellationToken);

        using var client = fixture.CreateClient(tenantA, userA);
        await client.PostAsync<JsonElement>("/api/probe/notify", new { }, cancellationToken);

        var pushed = await mine.Received.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        pushed.GetProperty("unreadCount").GetInt32().ShouldBe(1);
        pushed.GetProperty("notification").GetProperty("titleKey").GetString().ShouldBe("ui.probe.title");

        // 同租户其他用户、其他租户用户在给定时间内都收不到
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        sameTenantOther.Received.Task.IsCompleted.ShouldBeFalse();
        otherTenant.Received.Task.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Connection_IsClosedWhenTheTokenExpires_AndStopsReceivingNotifications()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var expiring = fixture.CreateHubConnection(tenant, user, tokenLifetime: TimeSpan.FromSeconds(2));
        expiring.On<JsonElement>("notification", payload => received.TrySetResult(payload));
        expiring.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await expiring.StartAsync(cancellationToken);

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);

        using var client = fixture.CreateClient(tenant, user);
        await client.PostAsync<JsonElement>("/api/probe/notify", new { }, cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        received.Task.IsCompleted.ShouldBeFalse("令牌到期后的连接不应再收到通知");
    }

    [Fact]
    public async Task Hub_RejectsConnectionWithoutAuthentication()
    {
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri("http://localhost/api/kernel/messages/hub"), options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => fixture.CreateHandler();
            })
            .Build();

        var failure = await Should.ThrowAsync<HttpRequestException>(() => connection.StartAsync(TestContext.Current.CancellationToken));

        failure.StatusCode.ShouldBeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ReadAndPaging_WorkPerUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = Guid.CreateVersion7();
        using var user = fixture.CreateClient(tenant);
        using var colleague = fixture.CreateClient(tenant);
        for (var i = 0; i < 3; i++)
        {
            await user.PostAsync<JsonElement>("/api/probe/notify", new { }, cancellationToken);
        }

        await colleague.PostAsync<JsonElement>("/api/probe/notify", new { }, cancellationToken);

        (await user.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(3);

        var first = await user.GetAsync<JsonElement>($"{Messages}/?limit=2", cancellationToken);
        first.GetArrayLength().ShouldBe(2);
        var cursor = first[1].GetProperty("id").GetGuid();
        var second = await user.GetAsync<JsonElement>($"{Messages}/?limit=2&beforeId={cursor}", cancellationToken);
        second.GetArrayLength().ShouldBe(1);

        var firstId = first[0].GetProperty("id").GetGuid();
        using var read = await user.SendAsync(HttpMethod.Post, $"{Messages}/{firstId}/read", null, cancellationToken);
        read.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await user.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(2);
        (await user.GetAsync<JsonElement>($"{Messages}/?unreadOnly=true", cancellationToken)).GetArrayLength().ShouldBe(2);

        // 同事的消息对我是 404
        var theirs = (await colleague.GetAsync<JsonElement>($"{Messages}/", cancellationToken))[0].GetProperty("id").GetGuid();
        using var foreign = await user.SendAsync(HttpMethod.Post, $"{Messages}/{theirs}/read", null, cancellationToken);
        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var all = await user.SendAsync(HttpMethod.Post, $"{Messages}/read-all", null, cancellationToken);
        all.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await user.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(0);
        (await colleague.GetAsync<JsonElement>($"{Messages}/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task ApprovalTodo_AppearsInTheApproversMessageCenter()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        var created = await admin.PostAsync<JsonElement>(
            "/api/basedata/users",
            new { values = new { account = "U-" + Guid.CreateVersion7().ToString("N")[^20..], name = "审批人", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) } },
            cancellationToken);
        var approver = created.GetProperty("id").GetGuid();
        using var save = await admin.SendAsync(
            HttpMethod.Put, "/api/kernel/approval/flows/probe.item", new { isEnabled = true, nodes = new[] { new { kind = "user", userIds = new[] { approver } } } }, cancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK);
        var item = await admin.PostAsync<JsonElement>("/api/probe/items", new { name = "审批单据" }, cancellationToken);

        await admin.PostAsync<JsonElement>($"/api/probe/items/{item.GetProperty("id").GetGuid()}/submit-approval", new { }, cancellationToken);

        using var approverClient = fixture.CreateClient(tenant, approver);
        var messages = await approverClient.GetAsync<JsonElement>($"{Messages}/", cancellationToken);
        var todo = messages.EnumerateArray().Single();
        todo.GetProperty("titleKey").GetString().ShouldBe("ui.kernel.notification.approval_todo.title");
        todo.GetProperty("category").GetString().ShouldBe("approval");
        todo.GetProperty("objectCode").GetString().ShouldBe("probe.item");
    }

    private async Task<Listener> ListenAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        var connection = fixture.CreateHubConnection(tenantId, userId);
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<JsonElement>("notification", payload => received.TrySetResult(payload));
        await connection.StartAsync(cancellationToken);
        return new Listener(connection, received);
    }

    private sealed class Listener(HubConnection connection, TaskCompletionSource<JsonElement> received) : IAsyncDisposable
    {
        public TaskCompletionSource<JsonElement> Received { get; } = received;

        public ValueTask DisposeAsync() => connection.DisposeAsync();
    }
}
