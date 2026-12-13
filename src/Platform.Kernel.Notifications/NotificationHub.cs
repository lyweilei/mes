using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Notifications;

/// <summary>
/// 实时推送连接（F-K12）。连接认证后由服务端按令牌里的租户与用户加入分组，客户端没有任何加组 / 退组方法，也不能自选分组（T9）；
/// 令牌里没有租户（如运营账号）的连接直接中止。浏览器 WebSocket 不能带请求头，令牌经 <c>access_token</c> 查询参数传入（OpenIddict 校验默认支持）。
/// </summary>
[Authorize]
internal sealed class NotificationHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        // 只取已认证主体的声明（与租户上下文中间件同一来源，T5）；后续方法调用不带请求作用域，所以在连接时一次性加组
        var principal = Context.User;
        if (!Guid.TryParse(principal?.FindFirstValue(TenantClaimTypes.TenantId), out var tenantId) || tenantId == Guid.Empty
            || !Guid.TryParse(principal.FindFirstValue(TenantClaimTypes.UserId), out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Tenant(tenantId)).ConfigureAwait(false);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.User(tenantId, userId)).ConfigureAwait(false);
        await base.OnConnectedAsync().ConfigureAwait(false);
    }
}
