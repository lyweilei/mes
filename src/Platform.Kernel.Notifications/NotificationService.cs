using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Errors;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Notifications.Domain;
using Platform.Kernel.Notifications.Persistence;

namespace Platform.Kernel.Notifications;

/// <summary>消息中心用例：发送（写库 + 实时推送）、列表、未读数、已读。每个用户只能读写自己的消息，别人的 ID 按不存在处理。</summary>
internal sealed class NotificationService(
    NotificationDbContext db,
    IRealtimePushService push,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : INotificationService
{
    public const int MaxPageSize = 100;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<int> SendAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TitleKey);
        if (!tenantContext.IsResolved)
        {
            throw new InvalidOperationException("没有租户上下文，不能发送站内消息。");
        }

        var recipients = request.Recipients.Where(id => id != Guid.Empty).Distinct().ToList();
        if (recipients.Count == 0)
        {
            return 0;
        }

        var argsJson = JsonSerializer.Serialize(request.Args ?? new Dictionary<string, string>(), _json);
        var now = timeProvider.GetUtcNow();
        var created = recipients
            .Select(userId => Notification.Create(userId, request.TitleKey, request.BodyKey, argsJson, request.Category, request.ObjectCode, request.RecordId, now))
            .ToList();

        var unread = await db.ExecuteInTransactionAsync(
            async token =>
            {
                db.Notifications.AddRange(created);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return await db.Notifications.AsNoTracking()
                    .Where(item => recipients.Contains(item.UserId) && item.ReadAt == null)
                    .GroupBy(item => item.UserId)
                    .Select(group => new { UserId = group.Key, Count = group.Count() })
                    .ToDictionaryAsync(item => item.UserId, item => item.Count, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        // 推送失败不影响消息已入库（用户下次打开消息中心仍能看到）
        foreach (var item in created)
        {
            try
            {
                await push.PushToUserAsync(item.UserId, RealtimeEvents.Notification, new NotificationPushDto(ToDto(item), unread.GetValueOrDefault(item.UserId)), cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // 实时推送是尽力而为
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                _ = exception;
            }
        }

        return created.Count;
    }

    public async Task<Result<IReadOnlyList<NotificationDto>>> ListAsync(bool unreadOnly, int? limit, Guid? beforeId, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var take = Math.Clamp(limit ?? 30, 1, MaxPageSize);
        var rows = await db.ExecuteInTransactionAsync(
            token =>
            {
                var query = db.Notifications.AsNoTracking().Where(item => item.UserId == user);
                if (unreadOnly)
                {
                    query = query.Where(item => item.ReadAt == null);
                }

                if (beforeId is { } cursor)
                {
                    query = query.Where(item => item.Id.CompareTo(cursor) < 0);
                }

                return query.OrderByDescending(item => item.Id).Take(take).ToListAsync(token);
            },
            cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<NotificationDto>>([.. rows.Select(ToDto)]);
    }

    public async Task<Result<UnreadCountDto>> UnreadCountAsync(CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var count = await db.ExecuteInTransactionAsync(
            token => db.Notifications.AsNoTracking().CountAsync(item => item.UserId == user && item.ReadAt == null, token),
            cancellationToken).ConfigureAwait(false);
        return new UnreadCountDto(count);
    }

    public async Task<Result> MarkReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        return await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                var item = await db.Notifications.SingleOrDefaultAsync(row => row.Id == id && row.UserId == user, token).ConfigureAwait(false);
                if (item is null)
                {
                    return AppError.NotFound();
                }

                item.MarkRead(timeProvider.GetUtcNow());
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result> MarkAllReadAsync(CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var now = timeProvider.GetUtcNow();
        await db.ExecuteInTransactionAsync(
            token => db.Notifications.Where(item => item.UserId == user && item.ReadAt == null).ExecuteUpdateAsync(set => set.SetProperty(item => item.ReadAt, now), token),
            cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    private static NotificationDto ToDto(Notification item) => new()
    {
        Id = item.Id,
        TitleKey = item.TitleKey,
        BodyKey = item.BodyKey,
        Args = JsonSerializer.Deserialize<Dictionary<string, string>>(item.Args, _json) ?? [],
        Category = item.Category,
        ObjectCode = item.ObjectCode,
        RecordId = item.RecordId,
        CreatedAt = item.CreatedAt,
        IsRead = item.ReadAt is not null,
    };
}
