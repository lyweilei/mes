using BuildingBlocks.Errors;

namespace Platform.Kernel.Messaging;

/// <summary>通知接收人类型（PRD F-K12）。</summary>
public enum NotificationRecipientKind
{
    /// <summary>角色：角色下全部启用用户。</summary>
    Role,

    /// <summary>指定用户。</summary>
    User,

    /// <summary>单据负责人：触发通知时由业务代码给出。</summary>
    Owner,
}

/// <summary>一个接收人配置。只有与 <see cref="Kind"/> 对应的属性有意义。</summary>
public sealed record NotificationRecipient
{
    public required NotificationRecipientKind Kind { get; init; }

    public Guid? RoleId { get; init; }

    public Guid? UserId { get; init; }
}

/// <summary>
/// 模块声明的「可配置通知规则的事件」，如 BOM 提交审核。租户没有配置规则时用 <see cref="DefaultRecipients"/>（启用）。
/// 事件显示名资源键 <c>notification.{事件代码}</c>；站内消息标题 / 正文资源键 <c>notification.{事件代码}.title</c> / <c>.body</c>，
/// 正文可用占位符 <c>{record}</c>（单据标识）与触发时附带的参数。
/// </summary>
/// <param name="EventCode">事件代码，以模块代码开头，如 <c>basedata.bom_submitted</c>。</param>
public sealed record NotificationEventDefinition(string EventCode)
{
    /// <summary>相关单据的业务对象代码，供消息跳转。</summary>
    public string? ObjectCode { get; init; }

    /// <summary>触发事件时是否会提供单据负责人；为否则规则里不能选「单据负责人」。</summary>
    public bool HasOwner { get; init; }

    /// <summary>租户未配置时的接收人。</summary>
    public IReadOnlyList<NotificationRecipient> DefaultRecipients { get; init; } = [];

    public string NameKey => $"notification.{EventCode}";

    public string TitleKey => $"notification.{EventCode}.title";

    public string BodyKey => $"notification.{EventCode}.body";
}

/// <summary>触发通知事件时业务代码提供的上下文。</summary>
public sealed record NotificationTrigger
{
    /// <summary>相关单据 ID。</summary>
    public Guid? RecordId { get; init; }

    /// <summary>单据标识（如编码），作为占位符 <c>{record}</c>。</summary>
    public string? RecordLabel { get; init; }

    /// <summary>单据负责人；事件声明了 <see cref="NotificationEventDefinition.HasOwner"/> 时提供。</summary>
    public Guid? OwnerUserId { get; init; }

    /// <summary>其他文案参数。</summary>
    public IReadOnlyDictionary<string, string>? Args { get; init; }
}

/// <summary>
/// 按租户配置的通知规则发送站内消息：事件 → 接收人（角色 / 指定用户 / 单据负责人）。业务代码只需触发事件，不关心发给谁。
/// 规则关闭或没有解析出任何启用的接收人时什么也不发。
/// </summary>
public interface INotificationDispatcher
{
    /// <summary>触发事件；返回发出的消息条数。事件代码未声明时抛出 <see cref="InvalidOperationException"/>（编程错误）。</summary>
    Task<int> TriggerAsync(string eventCode, NotificationTrigger trigger, CancellationToken cancellationToken);
}

/// <summary>通知规则错误码（docs/standards/04 §5 kernel）。</summary>
public static class NotificationRuleErrors
{
    /// <summary>该事件不支持通知规则。</summary>
    public static readonly ErrorCode EventUnknown = new("kernel.notification.event_unknown", ErrorKind.NotFound);
}
