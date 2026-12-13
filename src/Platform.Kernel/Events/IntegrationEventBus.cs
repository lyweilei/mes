using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Events;

/// <summary>集成事件总线的装配（BE-205）。</summary>
public static class IntegrationEventExtensions
{
    /// <summary>注册进程内集成事件总线与 <see cref="IIntegrationEventPublisher"/>；宿主调用一次。</summary>
    public static IServiceCollection AddIntegrationEvents(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantContext();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IntegrationEventRegistry>();
        services.TryAddScoped<IIntegrationEventPublisher, IntegrationEventBus>();
        return services;
    }

    /// <summary>登记一个事件消费者（模块在 <c>RegisterServices</c> 中调用）。同一事件可有多个消费者。</summary>
    public static IServiceCollection AddIntegrationEventConsumer<TEvent, TConsumer>(this IServiceCollection services)
        where TEvent : IIntegrationEvent
        where TConsumer : class, IIntegrationEventConsumer<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddIntegrationEvents();
        services.TryAddScoped<TConsumer>();
        services.AddSingleton(new IntegrationEventRegistration(typeof(TEvent), typeof(TConsumer)));
        return services;
    }
}

/// <summary>一条「事件 → 消费者」的登记。</summary>
internal sealed record IntegrationEventRegistration(Type EventType, Type ConsumerType);

internal sealed class IntegrationEventRegistry(IEnumerable<IntegrationEventRegistration> registrations)
{
    private readonly ILookup<Type, Type> _consumers = registrations.ToLookup(item => item.EventType, item => item.ConsumerType);

    public IEnumerable<Type> ConsumersOf(Type eventType) => _consumers[eventType];
}

/// <summary>
/// 进程内总线（T8）：发布时按当前租户上下文生成信封，再为每个消费者开一个独立的依赖注入作用域、
/// 用消息头重建租户上下文，把事件体反序列化出的副本交给消费者。消费方因此不依赖发布方的作用域（连接、事务、缓存的租户状态都不共享）。
/// 一个消费者失败只记错误日志，不影响其他消费者，也不让发布方的命令失败（发布方通常已提交）；
/// 需要「必达」时由 CAP 本地消息表（发件箱）接替，本类的对外接口不变。
/// </summary>
internal sealed partial class IntegrationEventBus(
    IServiceProvider services,
    ITenantContext tenantContext,
    IntegrationEventRegistry registry,
    TimeProvider timeProvider,
    ILogger<IntegrationEventBus> logger) : IIntegrationEventPublisher
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        if (tenantContext.TenantId is not { } tenantId)
        {
            throw new InvalidOperationException("没有租户上下文，不能发布集成事件。平台作业请使用 PublishForAsync。");
        }

        return PublishForAsync(tenantId, tenantContext.UserId, integrationEvent, cancellationToken);
    }

    public async Task PublishForAsync<TEvent>(Guid tenantId, Guid? userId, TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("租户 ID 不能为空 GUID。", nameof(tenantId));
        }

        var envelope = new IntegrationEventEnvelope(
            Guid.CreateVersion7(),
            typeof(TEvent).FullName ?? typeof(TEvent).Name,
            tenantId,
            userId,
            timeProvider.GetUtcNow(),
            JsonSerializer.Serialize(integrationEvent, _json));

        foreach (var consumerType in registry.ConsumersOf(typeof(TEvent)))
        {
            await DeliverAsync<TEvent>(consumerType, envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DeliverAsync<TEvent>(Type consumerType, IntegrationEventEnvelope envelope, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(envelope.TenantId, envelope.UserId);

            var copy = JsonSerializer.Deserialize<TEvent>(envelope.Payload, _json)
                ?? throw new InvalidOperationException($"事件 {envelope.EventType} 反序列化为空。");
            var consumer = (IIntegrationEventConsumer<TEvent>)scope.ServiceProvider.GetRequiredService(consumerType);
            await consumer.ConsumeAsync(copy, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // 一个消费者失败不能影响发布方与其他消费者；错误已记录
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogConsumerFailed(logger, exception, consumerType.Name, envelope.EventType, envelope.EventId, envelope.TenantId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "集成事件处理失败：消费者 {Consumer}，事件 {EventType}（{EventId}），租户 {TenantId}")]
    private static partial void LogConsumerFailed(ILogger logger, Exception exception, string consumer, string eventType, Guid eventId, Guid tenantId);
}
