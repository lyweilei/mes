using Microsoft.AspNetCore.SignalR;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Notifications;

/// <summary>实时推送的唯一出口：目标分组由当前租户上下文生成，调用方无法指定其他租户。</summary>
internal sealed class RealtimePushService(IHubContext<NotificationHub> hub, ITenantContext tenantContext) : IRealtimePushService
{
    public Task PushToUserAsync(Guid userId, string eventName, object payload, CancellationToken cancellationToken) =>
        hub.Clients.Group(RealtimeGroups.User(RequireTenant(), userId)).SendAsync(eventName, payload, cancellationToken);

    public Task PushToTenantAsync(string eventName, object payload, CancellationToken cancellationToken) =>
        hub.Clients.Group(RealtimeGroups.Tenant(RequireTenant())).SendAsync(eventName, payload, cancellationToken);

    private Guid RequireTenant() =>
        tenantContext.TenantId ?? throw new InvalidOperationException("没有租户上下文，不能实时推送。");
}
