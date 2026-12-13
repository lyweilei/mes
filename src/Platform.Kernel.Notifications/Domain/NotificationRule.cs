using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Notifications.Domain;

/// <summary>租户对某通知事件配置的接收人，表 <c>kernel.notification_rule</c>；每个租户每个事件至多一条。</summary>
[Audited("kernel.notification_rule", Category = "config", LabelProperty = "EventCode")]
internal sealed class NotificationRule : ITenantOwned, IVersioned
{
    private NotificationRule()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string EventCode { get; private set; } = "";

    public bool IsEnabled { get; private set; }

    /// <summary>接收人（jsonb，<c>NotificationRecipientDto</c> 数组）。</summary>
    public string Recipients { get; private set; } = "[]";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static NotificationRule Create(string eventCode, bool isEnabled, string recipientsJson, DateTimeOffset now, Guid? userId) => new()
    {
        Id = Guid.CreateVersion7(),
        EventCode = eventCode,
        IsEnabled = isEnabled,
        Recipients = recipientsJson,
        CreatedAt = now,
        UpdatedAt = now,
        UpdatedBy = userId,
    };

    public void Update(bool isEnabled, string recipientsJson, DateTimeOffset now, Guid? userId)
    {
        IsEnabled = isEnabled;
        Recipients = recipientsJson;
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}
