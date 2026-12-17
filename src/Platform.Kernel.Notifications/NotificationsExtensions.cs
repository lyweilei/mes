using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Messaging;
using Platform.Kernel.Notifications.Persistence;

namespace Platform.Kernel.Notifications;

/// <summary>消息中心与实时推送的装配（BE-203）。</summary>
public static class NotificationsExtensions
{
    /// <summary>注册消息上下文（<c>kernel</c> schema）、SignalR、<see cref="INotificationService"/> 与 <see cref="IRealtimePushService"/>；宿主在 <c>AddKernelData</c> 之后调用一次。</summary>
    public static IServiceCollection AddKernelNotifications(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSignalR();
        services.AddTenantDbContext<NotificationDbContext>(NotificationDbContext.SchemaName);
        services.TryAddScoped<NotificationService>();
        services.TryAddScoped<INotificationService>(provider => provider.GetRequiredService<NotificationService>());
        services.TryAddScoped<IRealtimePushService, RealtimePushService>();
        services.TryAddSingleton(provider => new NotificationEventCatalog(provider.GetRequiredService<Platform.Kernel.Modularity.AppModuleCatalog>()));
        services.TryAddScoped<NotificationRuleService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, NotificationConfigSection>());
        services.TryAddScoped<INotificationDispatcher, NotificationDispatcher>();
        return services;
    }

    /// <summary>映射消息接口与实时连接：<c>/api/kernel/messages/…</c>、<c>/api/kernel/messages/hub</c>。</summary>
    public static IEndpointRouteBuilder MapKernelNotifications(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapNotifications();
        return endpoints;
    }
}
