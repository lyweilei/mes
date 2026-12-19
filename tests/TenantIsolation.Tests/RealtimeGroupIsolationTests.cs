using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>SignalR 分组的租户隔离（QA-203，BE-203）：广播与按用户推送都限定在租户内，同一个用户 ID 出现在两个租户互不串线，客户端不能自选分组，没有租户的令牌连不上。</summary>
public class RealtimeGroupIsolationTests(IsolationHostFixture fixture)
{
    private const string EventName = "probe.realtime";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TenantBroadcast_ReachesEveryUserOfTheTenant_AndNobodyElse()
    {
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var a1 = await ListenAsync(tenantA, Guid.CreateVersion7());
        await using var a2 = await ListenAsync(tenantA, Guid.CreateVersion7());
        await using var b1 = await ListenAsync(tenantB, Guid.CreateVersion7());

        await PushToTenantAsync(tenantA, "hello");

        await a1.WaitForAsync("hello");
        await a2.WaitForAsync("hello");
        await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken);
        b1.Received.ShouldBeEmpty("其他租户的连接不在该租户的分组里");
    }

    [Fact]
    public async Task PushToUser_WhenTheSameUserIdIsConnectedInAnotherTenant_OnlyTheTargetTenantReceives()
    {
        var (tenantA, tenantB, sharedUserId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var inA = await ListenAsync(tenantA, sharedUserId);
        await using var inB = await ListenAsync(tenantB, sharedUserId);

        await PushToUserAsync(tenantA, sharedUserId, "for-a");

        await inA.WaitForAsync("for-a");
        await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken);
        inB.Received.ShouldBeEmpty("用户组名带租户前缀，同一个用户 ID 在另一个租户的连接不会收到");
    }

    [Fact]
    public async Task PushToUser_TargetingAUserOfAnotherTenant_ReachesNobody()
    {
        var (tenantA, tenantB, victim) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var sentinel = await ListenAsync(tenantA, Guid.CreateVersion7());
        await using var victimConnection = await ListenAsync(tenantB, victim);

        // 租户 A 的上下文里指向租户 B 的用户：目标组是 t:A:u:victim，没有人在里面
        await PushToUserAsync(tenantA, victim, "attack");
        await PushToTenantAsync(tenantA, "sentinel");

        await sentinel.WaitForAsync("sentinel");
        await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken);
        victimConnection.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task Client_CannotJoinGroupsOrCallAnyServerMethod()
    {
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var sentinel = await ListenAsync(tenantA, Guid.CreateVersion7());
        await using var attacker = await ListenAsync(tenantB, Guid.CreateVersion7());
        var tenantAGroup = $"t:{tenantA:N}:all";

        foreach (var method in new[] { "AddToGroup", "JoinGroup", "Subscribe", "SendToGroup", "OnConnectedAsync" })
        {
            await Should.ThrowAsync<HubException>(() => attacker.Connection.InvokeAsync(method, tenantAGroup, CancellationToken), $"客户端不应能调用 {method}");
        }

        await PushToTenantAsync(tenantA, "secret");
        await sentinel.WaitForAsync("secret");
        await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken);
        attacker.Received.ShouldBeEmpty("尝试加组失败，攻击者收不到其他租户的广播");
    }

    [Fact]
    public void Hub_DeclaresNoClientCallableMethods()
    {
        var hub = Type.GetType("Platform.Kernel.Notifications.NotificationHub, Platform.Kernel.Notifications").ShouldNotBeNull();

        // 只允许覆盖基类的生命周期方法（连接时由服务端加组）；任何新增的公开方法都会成为客户端可调用的入口
        var added = hub.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetBaseDefinition().DeclaringType == hub)
            .Select(method => method.Name)
            .ToList();
        added.ShouldBeEmpty("Hub 不得声明客户端可调用的方法：加组只能由服务端在连接时完成（T9）");
    }

    [Fact]
    public async Task OperatorToken_WithoutATenant_IsAbortedAndReceivesNothing()
    {
        var tenantA = Guid.CreateVersion7();
        var received = new ConcurrentQueue<string>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var ops = new HubConnectionBuilder()
            .WithUrl(new Uri("http://localhost/api/kernel/messages/hub"), options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => fixture.CreateHandler();
                options.Headers[Platform.Testing.TestAuthHandler.OpsRoleHeader] = "super_admin";
            })
            .Build();
        ops.On<JsonElement>(EventName, payload => received.Enqueue(payload.GetProperty("text").GetString()!));
        ops.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        try
        {
            await ops.StartAsync(CancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or OperationCanceledException)
        {
            closed.TrySetResult(); // 连接阶段就被拒绝同样符合预期
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15), CancellationToken);
        await PushToTenantAsync(tenantA, "x");
        await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken);
        received.ShouldBeEmpty();
    }

    private async Task<Listener> ListenAsync(Guid tenantId, Guid userId)
    {
        var connection = fixture.CreateHubConnection(tenantId, userId);
        var listener = new Listener(connection);
        connection.On<JsonElement>(EventName, payload => listener.Received.Enqueue(payload.GetProperty("text").GetString()!));
        await connection.StartAsync(CancellationToken);
        return listener;
    }

    private Task PushToTenantAsync(Guid tenantId, string text) =>
        InTenantAsync(tenantId, push => push.PushToTenantAsync(EventName, new { text }, CancellationToken));

    private Task PushToUserAsync(Guid tenantId, Guid userId, string text) =>
        InTenantAsync(tenantId, push => push.PushToUserAsync(userId, EventName, new { text }, CancellationToken));

    private async Task InTenantAsync(Guid tenantId, Func<IRealtimePushService, Task> action)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);
        await action(scope.ServiceProvider.GetRequiredService<IRealtimePushService>());
    }

    private sealed class Listener(HubConnection connection) : IAsyncDisposable
    {
        public HubConnection Connection { get; } = connection;

        public ConcurrentQueue<string> Received { get; } = new();

        public async Task WaitForAsync(string text)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!Received.Contains(text))
            {
                watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10), $"等待消息 {text} 超时");
                await Task.Delay(50, CancellationToken);
            }
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }
}
