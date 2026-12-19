using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Events;
using Platform.Kernel.MultiTenancy;
using TenantIsolation.Tests.Hosting;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests;

/// <summary>集成事件的租户隔离（QA-203，BE-205）：租户随消息头传递、消费者在重建的上下文里读写，事件体无法冒充租户，一个租户的失败不影响其他租户。</summary>
public class IntegrationEventIsolationTests(IsolationHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Consumer_WritesIntoThePublishersTenantOnly()
    {
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var name = Unique("own");

        await PublishAsync(tenantA, Guid.CreateVersion7(), new ProbeItemTouchedIntegrationEvent(name));

        (await ItemNamesAsync(tenantA)).ShouldContain("event:" + name);
        (await ItemNamesAsync(tenantB)).ShouldBeEmpty("消费者写入的数据受 RLS 约束，其他租户读不到");
        var seen = Observed(name).Single();
        seen.TenantId.ShouldBe(tenantA);
    }

    [Fact]
    public async Task Consumer_SeesThePublishersUser_AndTheTenantComesFromTheHeaderNotFromTheEventBody()
    {
        var (tenantA, tenantB, user) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var name = Unique("spoof");

        // 事件体声称属于租户 B；租户只认消息头（发布方上下文）
        await PublishAsync(tenantA, user, new ProbeItemTouchedIntegrationEvent(name, ClaimedTenantId: tenantB));

        var seen = Observed(name).Single();
        seen.TenantId.ShouldBe(tenantA);
        seen.UserId.ShouldBe(user);
        (await ItemNamesAsync(tenantA)).ShouldContain("event:" + name);
        (await ItemNamesAsync(tenantB)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ManyTenantsPublishingConcurrently_EachGetsOnlyItsOwnEvents()
    {
        var tenants = Enumerable.Range(0, 6).Select(_ => Guid.CreateVersion7()).ToArray();
        const int PerTenant = 8;

        await Task.WhenAll(tenants.SelectMany(tenant => Enumerable.Range(0, PerTenant).Select(i =>
            Task.Run(() => PublishAsync(tenant, null, new ProbeItemTouchedIntegrationEvent($"{tenant:N}-{i}")), CancellationToken))));

        foreach (var tenant in tenants)
        {
            var names = await ItemNamesAsync(tenant);
            names.Count.ShouldBe(PerTenant, $"租户 {tenant:N} 应恰好收到自己的 {PerTenant} 条事件");
            names.ShouldAllBe(item => item.StartsWith($"event:{tenant:N}-", StringComparison.Ordinal), "不能混入其他租户的事件");
        }

        ProbeLog().Items.Where(item => item.Name.Contains('-', StringComparison.Ordinal) && tenants.Any(t => item.Name.StartsWith(t.ToString("N"), StringComparison.Ordinal)))
            .ShouldAllBe(item => item.Name.StartsWith(item.TenantId!.Value.ToString("N"), StringComparison.Ordinal), "消费者看到的租户必须等于事件发布方租户");
    }

    [Fact]
    public async Task PlatformPublishForAnotherTenant_RunsConsumersInThatTenant()
    {
        var (ambient, target) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var name = Unique("platform");

        // 平台作业没有请求上下文：显式指定租户发布，与调用方作用域里恰好存在的租户无关
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(ambient, null);
            await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>()
                .PublishForAsync(target, null, new ProbeItemTouchedIntegrationEvent(name), CancellationToken);
        }

        (await ItemNamesAsync(target)).ShouldContain("event:" + name);
        (await ItemNamesAsync(ambient)).ShouldBeEmpty();
        Observed(name).Single().TenantId.ShouldBe(target);
    }

    [Fact]
    public async Task Publishing_WithoutTenantContext_IsRefused_AndEmptyTenantIsRefused()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();

        await Should.ThrowAsync<InvalidOperationException>(() => publisher.PublishAsync(new ProbeItemTouchedIntegrationEvent("no-tenant"), CancellationToken));
        await Should.ThrowAsync<ArgumentException>(() => publisher.PublishForAsync(Guid.Empty, null, new ProbeItemTouchedIntegrationEvent("empty-tenant"), CancellationToken));
        Observed("no-tenant").ShouldBeEmpty();
        Observed("empty-tenant").ShouldBeEmpty();
    }

    [Fact]
    public async Task FailingConsumerInOneTenant_DoesNotStopOtherConsumersOrOtherTenants()
    {
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var failing = "fail:" + Unique("a");
        var fine = Unique("b");

        await PublishAsync(tenantA, null, new ProbeItemTouchedIntegrationEvent(failing)); // 发布方不会因消费者失败而失败
        await PublishAsync(tenantB, null, new ProbeItemTouchedIntegrationEvent(fine));

        (await ItemNamesAsync(tenantA)).ShouldContain("event:" + failing, "同一事件的其他消费者照常执行");
        (await ItemNamesAsync(tenantB)).ShouldContain("event:" + fine);
    }

    [Fact]
    public async Task EventConsumerRealtimePush_ReachesOnlyTheEventsTenant()
    {
        var (tenantA, tenantB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var received = new ConcurrentQueue<string>();
        var receivedByOther = new ConcurrentQueue<string>();
        await using var inA = Listen(tenantA, received);
        await using var inB = Listen(tenantB, receivedByOther);
        await inA.StartAsync(CancellationToken);
        await inB.StartAsync(CancellationToken);
        var name = Unique("push");

        await PublishAsync(tenantA, null, new ProbeItemTouchedIntegrationEvent(name));

        await WaitUntilAsync(() => received.Contains(name));
        await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken);
        receivedByOther.ShouldBeEmpty("消费者在事件租户的上下文里推送，其他租户的连接收不到");
    }

    private HubConnection Listen(Guid tenant, ConcurrentQueue<string> sink)
    {
        var connection = fixture.CreateHubConnection(tenant, Guid.CreateVersion7());
        connection.On<JsonElement>(ProbeItemTouchedConsumer.PushEvent, payload => sink.Enqueue(payload.GetProperty("name").GetString()!));
        return connection;
    }

    private async Task PublishAsync(Guid tenant, Guid? user, ProbeItemTouchedIntegrationEvent integrationEvent)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant, user);
        await scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>().PublishAsync(integrationEvent, CancellationToken);
    }

    private async Task<List<string>> ItemNamesAsync(Guid tenant)
    {
        var client = fixture.CreateClient(tenant);
        var items = await client.GetAsync<List<ProbeItemDto>>("/api/probe/items", CancellationToken);
        return [.. items.Select(item => item.Name)];
    }

    private ProbeEventLog ProbeLog() => fixture.Services.GetRequiredService<ProbeEventLog>();

    private List<ProbeEventObservation> Observed(string name) => [.. ProbeLog().Items.Where(item => item.Name == name)];

    private static string Unique(string prefix) => $"{prefix}-{Guid.CreateVersion7():N}";

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10), "等待超时");
            await Task.Delay(50, CancellationToken);
        }
    }
}
