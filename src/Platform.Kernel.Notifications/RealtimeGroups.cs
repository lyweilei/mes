namespace Platform.Kernel.Notifications;

/// <summary>SignalR 分组名：一律带租户前缀 <c>t:{tenantId}:</c>，只由服务端生成并在连接建立时加入（T9）。</summary>
internal static class RealtimeGroups
{
    public static string Tenant(Guid tenantId) => $"t:{tenantId:N}:all";

    public static string User(Guid tenantId, Guid userId) => $"t:{tenantId:N}:u:{userId:N}";
}
