using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Notifications.Domain;

/// <summary>某个用户收到的一条站内消息，表 <c>kernel.notification</c>。每个接收人一行，已读状态各自独立。</summary>
internal sealed class Notification : ITenantOwned
{
    private Notification()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>接收人。</summary>
    public Guid UserId { get; private set; }

    public string TitleKey { get; private set; } = "";

    public string? BodyKey { get; private set; }

    /// <summary>文案参数（jsonb，字符串字典）。</summary>
    public string Args { get; private set; } = "{}";

    public string Category { get; private set; } = "system";

    public string? ObjectCode { get; private set; }

    public Guid? RecordId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(Guid userId, string titleKey, string? bodyKey, string argsJson, string category, string? objectCode, Guid? recordId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        TitleKey = titleKey,
        BodyKey = bodyKey,
        Args = argsJson,
        Category = category,
        ObjectCode = objectCode,
        RecordId = recordId,
        CreatedAt = now,
    };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}
