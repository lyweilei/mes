using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Events;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;

namespace TenantIsolation.Tests.Probe;

/// <summary>探针集成事件（QA-203）：消费者在重建的租户上下文里写探针单据、实时推送，并登记自己看到的租户。事件体里的 <see cref="ClaimedTenantId"/> 故意用来冒充其他租户。</summary>
public sealed record ProbeItemTouchedIntegrationEvent(string Name, Guid? ClaimedTenantId = null) : IIntegrationEvent;

/// <summary>消费者看到的上下文记录。</summary>
public sealed record ProbeEventObservation(string Name, Guid? TenantId, Guid? UserId);

public sealed class ProbeEventLog
{
    private readonly ConcurrentQueue<ProbeEventObservation> _items = new();

    public IReadOnlyCollection<ProbeEventObservation> Items => [.. _items];

    public void Add(ProbeEventObservation observation) => _items.Enqueue(observation);
}

/// <summary>在消费者的租户上下文里写一条探针单据，并向该租户推送实时消息。</summary>
public sealed class ProbeItemTouchedConsumer(ProbeDbContext db, ITenantContext tenant, ProbeEventLog log, IRealtimePushService push)
    : IIntegrationEventConsumer<ProbeItemTouchedIntegrationEvent>
{
    public const string PushEvent = "probe.event";

    public async Task ConsumeAsync(ProbeItemTouchedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        log.Add(new ProbeEventObservation(integrationEvent.Name, tenant.TenantId, tenant.UserId));
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                db.Items.Add(new ProbeItem { Name = "event:" + integrationEvent.Name });
                await db.SaveChangesAsync(token);
            },
            cancellationToken);
        await push.PushToTenantAsync(PushEvent, new { name = integrationEvent.Name }, cancellationToken);
    }
}

/// <summary>名字以 <c>fail:</c> 开头的事件会让它抛出异常，用来验证一个租户的失败不影响其他租户与其他消费者。</summary>
public sealed class ProbeFailingConsumer : IIntegrationEventConsumer<ProbeItemTouchedIntegrationEvent>
{
    public Task ConsumeAsync(ProbeItemTouchedIntegrationEvent integrationEvent, CancellationToken cancellationToken) =>
        integrationEvent.Name.StartsWith("fail:", StringComparison.Ordinal)
            ? throw new InvalidOperationException("探针消费者故意失败。")
            : Task.CompletedTask;
}

internal static class ProbeEventRegistration
{
    public static IServiceCollection AddProbeEvents(this IServiceCollection services)
    {
        services.AddSingleton<ProbeEventLog>();
        services.AddIntegrationEventConsumer<ProbeItemTouchedIntegrationEvent, ProbeFailingConsumer>();
        services.AddIntegrationEventConsumer<ProbeItemTouchedIntegrationEvent, ProbeItemTouchedConsumer>();
        return services;
    }
}
