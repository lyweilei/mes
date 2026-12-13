using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Notifications;

/// <summary>消息中心接口（F-K12），挂在 <c>/api/kernel/messages</c> 下。只要求登录：每个用户只能读写自己的消息，别人的消息 ID 按不存在处理。</summary>
internal static class NotificationEndpoints
{
    public static void MapNotifications(this IEndpointRouteBuilder kernel)
    {
        var messages = kernel.MapGroup("/messages").RequireAuthorization();

        messages.MapGet("/", async (bool? unreadOnly, int? limit, Guid? beforeId, NotificationService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(unreadOnly ?? false, limit, beforeId, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListMessages")
            .WithSummary("我的站内消息（新的在前；beforeId 为上一页最后一条的 ID）")
            .Produces<List<NotificationDto>>();

        messages.MapGet("/unread-count", async (NotificationService service, CancellationToken cancellationToken) =>
                (await service.UnreadCountAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetUnreadMessageCount")
            .WithSummary("未读消息数")
            .Produces<UnreadCountDto>();

        messages.MapPost("/{id:guid}/read", async (Guid id, NotificationService service, CancellationToken cancellationToken) =>
                (await service.MarkReadAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("MarkMessageRead")
            .WithSummary("标记一条消息已读");

        messages.MapPost("/read-all", async (NotificationService service, CancellationToken cancellationToken) =>
                (await service.MarkAllReadAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("MarkAllMessagesRead")
            .WithSummary("全部标记已读");

        var rules = kernel.MapGroup("/notification-rules").RequireAuthorization();

        rules.MapGet("/", async (NotificationRuleService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NotificationRuleView)
            .WithName("ListNotificationRules")
            .WithSummary("可配置通知规则的事件及其接收人（未配置的显示事件默认规则）")
            .Produces<List<NotificationRuleDto>>();

        rules.MapGet("/{eventCode}", async (string eventCode, NotificationRuleService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(eventCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NotificationRuleView)
            .WithName("GetNotificationRule")
            .WithSummary("单个事件的通知规则")
            .Produces<NotificationRuleDto>();

        rules.MapPut("/{eventCode}", async (string eventCode, SaveNotificationRuleRequest request, NotificationRuleService service, CancellationToken cancellationToken) =>
                (await service.SaveAsync(eventCode, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.NotificationRuleManage)
            .WithName("SaveNotificationRule")
            .WithSummary("保存通知规则（只影响之后触发的事件；已保存过的规则必须带回 version）")
            .Produces<NotificationRuleDto>();

        // 连接本身不访问租户数据；加组按令牌里的租户进行，隔离由 RealtimeGroupsTests 与 NotificationHubTests 保证
        // 令牌到期时服务端关闭连接：认证到期时间由 OpenIddict 校验端写入认证属性（ExpiresUtc，见 Identity 集成测试），
        // 客户端收到关闭后用刷新后的令牌重连；否则长连接会在令牌过期后继续收到业务通知
        messages.MapHub<NotificationHub>("/hub", options => options.CloseOnAuthenticationExpiration = true)
            .ExemptFromTenantIsolation("SignalR 连接：分组由服务端按令牌租户生成（T9），隔离见 NotificationHubTests");
    }
}
