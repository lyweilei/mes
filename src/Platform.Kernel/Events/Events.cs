namespace Platform.Kernel.Events;

/// <summary>
/// 集成事件（跨模块通信的唯一写通道，docs/standards/01 §5 T8）。声明在发布方模块的 <c>*.Contracts</c> 里，
/// 类型名为「过去式 + <c>IntegrationEvent</c>」，必须能被 System.Text.Json 往返序列化（事件按消息传递，消费方拿到的是副本）。
/// 事件体里不要放租户标识：租户随消息头传递，由内核在消费方的作用域里重建。
/// </summary>
public interface IIntegrationEvent;

/// <summary>集成事件消费者。消费者在独立的依赖注入作用域里执行，租户上下文已按发布方的租户重建。</summary>
/// <typeparam name="TEvent">处理的事件。</typeparam>
public interface IIntegrationEventConsumer<in TEvent>
    where TEvent : IIntegrationEvent
{
    Task ConsumeAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}

/// <summary>
/// 集成事件发布入口。业务代码只能经它发布：消息头由内核按当前租户上下文生成，调用方无法指定或伪造租户（除平台作业显式使用的 <see cref="PublishForAsync{TEvent}"/>）。
/// </summary>
public interface IIntegrationEventPublisher
{
    /// <summary>以当前租户与用户发布事件；没有租户上下文时抛出 <see cref="InvalidOperationException"/>。</summary>
    Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent;

    /// <summary>
    /// 以指定租户发布事件，仅供没有请求上下文的平台流程使用（租户开通、后台作业；这类代码已按 <c>[PlatformOperation]</c> 管控）。
    /// 租户必须来自可信来源，不得来自请求数据。
    /// </summary>
    Task PublishForAsync<TEvent>(Guid tenantId, Guid? userId, TEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : IIntegrationEvent;
}

/// <summary>
/// 事件信封：消息头 + 序列化后的事件体。进程内总线用它隔离发布方与消费方；
/// 将来换成消息队列（CAP）时消息头原样映射为队列的消息头，消费方不用改。
/// </summary>
/// <param name="EventId">事件唯一标识（消费端幂等去重用）。</param>
/// <param name="EventType">事件类型名（完整名）。</param>
/// <param name="TenantId">发布方租户。</param>
/// <param name="UserId">触发事件的用户；系统作业为空。</param>
/// <param name="OccurredAt">发生时间。</param>
/// <param name="Payload">事件体（JSON）。</param>
public sealed record IntegrationEventEnvelope(Guid EventId, string EventType, Guid TenantId, Guid? UserId, DateTimeOffset OccurredAt, string Payload)
{
    /// <summary>消息头名：租户。</summary>
    public const string TenantHeader = "tenant_id";

    /// <summary>消息头名：用户。</summary>
    public const string UserHeader = "user_id";

    /// <summary>消息头名：事件标识。</summary>
    public const string EventIdHeader = "event_id";

    /// <summary>消息头名：事件类型。</summary>
    public const string EventTypeHeader = "event_type";

    /// <summary>消息头名：发生时间（ISO 8601）。</summary>
    public const string OccurredAtHeader = "occurred_at";

    /// <summary>消息头（供队列实现原样携带）。</summary>
    public IReadOnlyDictionary<string, string> Headers
    {
        get
        {
            var headers = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [EventIdHeader] = EventId.ToString(),
                [EventTypeHeader] = EventType,
                [TenantHeader] = TenantId.ToString(),
                [OccurredAtHeader] = OccurredAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            };
            if (UserId is { } user)
            {
                headers[UserHeader] = user.ToString();
            }

            return headers;
        }
    }
}
