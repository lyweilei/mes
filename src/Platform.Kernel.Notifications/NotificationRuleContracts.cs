namespace Platform.Kernel.Notifications;

/// <summary>接收人（接口形态）。<see cref="Kind"/>：<c>role</c> / <c>user</c> / <c>owner</c>。</summary>
public sealed record NotificationRecipientDto
{
    public string? Kind { get; init; }

    public Guid? RoleId { get; init; }

    public Guid? UserId { get; init; }
}

/// <summary>可配置通知规则的事件及其当前规则。</summary>
public sealed record NotificationRuleDto
{
    public required string EventCode { get; init; }

    /// <summary>事件显示名资源键。</summary>
    public required string NameKey { get; init; }

    public string? ObjectCode { get; init; }

    /// <summary>事件是否提供「单据负责人」。</summary>
    public required bool HasOwner { get; init; }

    public required bool IsEnabled { get; init; }

    public required IReadOnlyList<NotificationRecipientDto> Recipients { get; init; }

    /// <summary>租户是否保存过规则（否则展示的是事件的默认规则）。</summary>
    public required bool IsConfigured { get; init; }

    /// <summary>已保存过的规则的版本，修改时带回。</summary>
    public long? Version { get; init; }
}

public sealed record SaveNotificationRuleRequest
{
    public bool IsEnabled { get; init; }

    public IReadOnlyList<NotificationRecipientDto>? Recipients { get; init; }

    /// <summary>已保存过的规则必填（乐观并发）。</summary>
    public long? Version { get; init; }
}
