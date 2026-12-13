using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Errors;
using Platform.Kernel.Messaging;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Notifications.Domain;
using Platform.Kernel.Notifications.Persistence;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Notifications;

/// <summary>全部模块声明的通知事件。</summary>
internal sealed class NotificationEventCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, NotificationEventDefinition> _items = modules.Modules
        .SelectMany(module => module.NotificationEvents)
        .ToDictionary(item => item.EventCode, StringComparer.Ordinal);

    public IReadOnlyCollection<NotificationEventDefinition> Items => _items.Values;

    public NotificationEventDefinition? Find(string eventCode) => _items.GetValueOrDefault(eventCode);
}

/// <summary>接收人在接口、存储（jsonb）与领域类型之间的转换。</summary>
internal static class NotificationRecipientWire
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public const int MaxRecipients = 50;

    public static string Serialize(IReadOnlyList<NotificationRecipient> recipients) => JsonSerializer.Serialize(recipients, _json);

    public static IReadOnlyList<NotificationRecipient> Deserialize(string json) => JsonSerializer.Deserialize<List<NotificationRecipient>>(json, _json) ?? [];

    public static NotificationRecipientDto ToDto(NotificationRecipient recipient) => new()
    {
        Kind = recipient.Kind switch
        {
            NotificationRecipientKind.Role => "role",
            NotificationRecipientKind.User => "user",
            _ => "owner",
        },
        RoleId = recipient.RoleId,
        UserId = recipient.UserId,
    };

    /// <summary>校验并转换；错误按 <c>recipients[i].field</c> 报告。</summary>
    public static (IReadOnlyList<NotificationRecipient> Recipients, IReadOnlyList<FieldError> Errors) FromDtos(
        IReadOnlyList<NotificationRecipientDto>? dtos, bool hasOwner)
    {
        var errors = new List<FieldError>();
        var result = new List<NotificationRecipient>();
        var list = dtos ?? [];
        if (list.Count > MaxRecipients)
        {
            errors.Add(FieldError.Validation("recipients", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxRecipients }));
            return (result, errors);
        }

        for (var i = 0; i < list.Count; i++)
        {
            var dto = list[i];
            var path = $"recipients[{i}]";
            switch (dto.Kind)
            {
                case "role" when dto.RoleId is { } roleId:
                    result.Add(new NotificationRecipient { Kind = NotificationRecipientKind.Role, RoleId = roleId });
                    break;
                case "role":
                    errors.Add(FieldError.Validation($"{path}.roleId", "validation.required"));
                    break;
                case "user" when dto.UserId is { } userId:
                    result.Add(new NotificationRecipient { Kind = NotificationRecipientKind.User, UserId = userId });
                    break;
                case "user":
                    errors.Add(FieldError.Validation($"{path}.userId", "validation.required"));
                    break;
                case "owner" when hasOwner:
                    result.Add(new NotificationRecipient { Kind = NotificationRecipientKind.Owner });
                    break;
                default:
                    errors.Add(FieldError.Validation($"{path}.kind", "validation.option_invalid"));
                    break;
            }
        }

        // 去重：同一角色 / 用户 / 负责人只保留一次
        var distinct = result.DistinctBy(item => (item.Kind, item.RoleId, item.UserId)).ToList();
        return (distinct, errors);
    }
}

/// <summary>通知规则配置用例（F-K12）。</summary>
internal sealed class NotificationRuleService(
    NotificationDbContext db,
    NotificationEventCatalog catalog,
    ITenantContext tenantContext,
    IRoleDirectory roles,
    IOrganizationDirectory organization,
    TimeProvider timeProvider)
{
    public async Task<Result<IReadOnlyList<NotificationRuleDto>>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var stored = await db.ExecuteInTransactionAsync(token => db.Rules.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<NotificationRuleDto>>([.. catalog.Items.OrderBy(item => item.EventCode, StringComparer.Ordinal)
            .Select(item => ToDto(item, stored.Find(rule => rule.EventCode == item.EventCode)))]);
    }

    public async Task<Result<NotificationRuleDto>> GetAsync(string eventCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(eventCode) is not { } definition)
        {
            return new AppError(NotificationRuleErrors.EventUnknown);
        }

        var rule = await db.ExecuteInTransactionAsync(
            token => db.Rules.AsNoTracking().SingleOrDefaultAsync(item => item.EventCode == eventCode, token), cancellationToken).ConfigureAwait(false);
        return ToDto(definition, rule);
    }

    public async Task<Result<NotificationRuleDto>> SaveAsync(string eventCode, SaveNotificationRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(eventCode) is not { } definition)
        {
            return new AppError(NotificationRuleErrors.EventUnknown);
        }

        var (recipients, errors) = NotificationRecipientWire.FromDtos(request.Recipients, definition.HasOwner);
        var fieldErrors = errors.ToList();
        if (fieldErrors.Count == 0)
        {
            var roleIds = recipients.Where(item => item.RoleId is not null).Select(item => item.RoleId!.Value).ToList();
            var userIds = recipients.Where(item => item.UserId is not null).Select(item => item.UserId!.Value).ToList();
            var existingRoles = roleIds.Count == 0 ? new HashSet<Guid>() : await roles.GetExistingRoleIdsAsync(roleIds, cancellationToken).ConfigureAwait(false);
            var existingUsers = userIds.Count == 0 ? new HashSet<Guid>() : await organization.GetExistingUserIdsAsync(userIds, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < recipients.Count; i++)
            {
                if ((recipients[i].RoleId is { } role && !existingRoles.Contains(role)) || (recipients[i].UserId is { } user && !existingUsers.Contains(user)))
                {
                    fieldErrors.Add(FieldError.Validation($"recipients[{i}]", "validation.reference_invalid"));
                }
            }
        }

        if (fieldErrors.Count > 0)
        {
            return AppError.Validation(fieldErrors);
        }

        var json = NotificationRecipientWire.Serialize(recipients);
        try
        {
            return await db.ExecuteInTransactionAsync<Result<NotificationRuleDto>>(
                async token =>
                {
                    var rule = await db.Rules.SingleOrDefaultAsync(item => item.EventCode == eventCode, token).ConfigureAwait(false);
                    var now = timeProvider.GetUtcNow();
                    if (rule is null)
                    {
                        rule = NotificationRule.Create(eventCode, request.IsEnabled, json, now, tenantContext.UserId);
                        db.Rules.Add(rule);
                    }
                    else
                    {
                        if (request.Version is not { } version)
                        {
                            return AppError.Validation(FieldError.Validation("version", "validation.required"));
                        }

                        rule.Update(request.IsEnabled, json, now, tenantContext.UserId);
                        db.ExpectVersion(rule, version);
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(definition, rule);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException) when (request.Version is null)
        {
            throw new ConcurrencyConflictException($"通知规则 {eventCode} 已被他人保存。");
        }
    }

    private static NotificationRuleDto ToDto(NotificationEventDefinition definition, NotificationRule? rule) => new()
    {
        EventCode = definition.EventCode,
        NameKey = definition.NameKey,
        ObjectCode = definition.ObjectCode,
        HasOwner = definition.HasOwner,
        IsEnabled = rule?.IsEnabled ?? true,
        Recipients = [.. (rule is null ? definition.DefaultRecipients : NotificationRecipientWire.Deserialize(rule.Recipients)).Select(NotificationRecipientWire.ToDto)],
        IsConfigured = rule is not null,
        Version = rule is null ? null : rule.Version,
    };
}

/// <summary>
/// 按规则发送通知。接收人解析：角色取全部成员、指定用户、单据负责人（触发时给出），去重后只保留启用的用户。
/// 租户未配置规则时用事件声明的默认接收人。
/// </summary>
internal sealed class NotificationDispatcher(
    NotificationDbContext db,
    NotificationEventCatalog catalog,
    INotificationService notifications,
    IRoleDirectory roles,
    IOrganizationDirectory organization) : INotificationDispatcher
{
    public async Task<int> TriggerAsync(string eventCode, NotificationTrigger trigger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        var definition = catalog.Find(eventCode) ?? throw new InvalidOperationException($"通知事件 {eventCode} 没有声明。");

        var rule = await db.ExecuteInTransactionAsync(
            token => db.Rules.AsNoTracking().SingleOrDefaultAsync(item => item.EventCode == eventCode, token), cancellationToken).ConfigureAwait(false);
        if (rule is { IsEnabled: false })
        {
            return 0;
        }

        var configured = rule is null ? definition.DefaultRecipients : NotificationRecipientWire.Deserialize(rule.Recipients);
        var candidates = new HashSet<Guid>();
        foreach (var recipient in configured)
        {
            switch (recipient.Kind)
            {
                case NotificationRecipientKind.Role when recipient.RoleId is { } roleId:
                    candidates.UnionWith(await roles.GetRoleUserIdsAsync(roleId, cancellationToken).ConfigureAwait(false));
                    break;
                case NotificationRecipientKind.User when recipient.UserId is { } userId:
                    candidates.Add(userId);
                    break;
                case NotificationRecipientKind.Owner when trigger.OwnerUserId is { } owner:
                    candidates.Add(owner);
                    break;
            }
        }

        if (candidates.Count == 0)
        {
            return 0;
        }

        var enabled = await organization.GetEnabledUserIdsAsync(candidates, cancellationToken).ConfigureAwait(false);
        var args = new Dictionary<string, string>(trigger.Args ?? new Dictionary<string, string>(), StringComparer.Ordinal)
        {
            ["record"] = trigger.RecordLabel ?? string.Empty,
        };
        return await notifications.SendAsync(
            new NotificationRequest
            {
                Recipients = [.. candidates.Where(enabled.Contains)],
                TitleKey = definition.TitleKey,
                BodyKey = definition.BodyKey,
                Args = args,
                Category = "notice",
                ObjectCode = definition.ObjectCode,
                RecordId = trigger.RecordId,
            },
            cancellationToken).ConfigureAwait(false);
    }
}
