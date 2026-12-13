namespace Platform.Kernel.Messaging;

/// <summary>一条站内消息的内容。文案用资源键 + 参数，不存中文（规范 05）；前端按键渲染并可据 <see cref="ObjectCode"/> / <see cref="RecordId"/> 跳转单据。</summary>
public sealed record NotificationRequest
{
    /// <summary>接收人（当前租户内的用户 ID，去重）。</summary>
    public required IReadOnlyCollection<Guid> Recipients { get; init; }

    /// <summary>标题资源键，如 <c>ui.kernel.notification.approval_todo.title</c>。</summary>
    public required string TitleKey { get; init; }

    /// <summary>正文资源键；可为空。</summary>
    public string? BodyKey { get; init; }

    /// <summary>文案占位符参数。</summary>
    public IReadOnlyDictionary<string, string>? Args { get; init; }

    /// <summary>分类，用于消息中心筛选与图标，如 <c>approval</c>、<c>system</c>。</summary>
    public string Category { get; init; } = "system";

    /// <summary>相关单据的业务对象代码，供跳转。</summary>
    public string? ObjectCode { get; init; }

    /// <summary>相关单据 ID，供跳转。</summary>
    public Guid? RecordId { get; init; }
}

/// <summary>
/// 站内消息服务（F-K12）。消息写入租户的消息中心并实时推送给在线用户。只发给当前租户（取自 <c>ITenantContext</c>）的用户；
/// 在集成事件消费者、审批回调等已建立租户上下文的位置调用即可。
/// </summary>
public interface INotificationService
{
    /// <summary>给每个接收人各写一条消息并实时推送；返回写入的条数。接收人为空时什么也不做。</summary>
    Task<int> SendAsync(NotificationRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// 实时推送（SignalR，T9）：业务代码只能经它推送，目标一律限定在当前租户内（分组名带租户前缀 <c>t:{tenantId}:…</c>，由内核生成，
/// 客户端不能自选分组）。
/// </summary>
public interface IRealtimePushService
{
    /// <summary>推送给当前租户的某个用户（该用户所有在线连接）。</summary>
    Task PushToUserAsync(Guid userId, string eventName, object payload, CancellationToken cancellationToken);

    /// <summary>推送给当前租户的全部在线用户。</summary>
    Task PushToTenantAsync(string eventName, object payload, CancellationToken cancellationToken);
}
