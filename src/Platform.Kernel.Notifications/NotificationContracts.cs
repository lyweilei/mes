namespace Platform.Kernel.Notifications;

/// <summary>消息中心里的一条消息。</summary>
public sealed record NotificationDto
{
    public required Guid Id { get; init; }

    public required string TitleKey { get; init; }

    public string? BodyKey { get; init; }

    public required IReadOnlyDictionary<string, string> Args { get; init; }

    public required string Category { get; init; }

    public string? ObjectCode { get; init; }

    public Guid? RecordId { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required bool IsRead { get; init; }
}

/// <summary>未读数。</summary>
public sealed record UnreadCountDto(int Count);

/// <summary>实时推送给在线用户的新消息（事件名 <c>notification</c>）：消息本身与推送后的未读数。</summary>
public sealed record NotificationPushDto(NotificationDto Notification, int UnreadCount);

/// <summary>客户端订阅的 SignalR 事件名。</summary>
public static class RealtimeEvents
{
    /// <summary>新站内消息。</summary>
    public const string Notification = "notification";
}
