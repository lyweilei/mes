using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Messaging;
using Platform.Kernel.Notifications.Domain;
using Platform.Kernel.Notifications.Persistence;

namespace Platform.Kernel.Notifications;

/// <summary>
/// 配置包的「通知规则」分区（BE-406）：每个已配置的事件一条（开关 + 接收人）。接收人里角色用可移植的角色引用，
/// 「负责人」原样保留；指定用户是租户自己的人，不进配置包（导出时带提示，导入时不会有）。
/// </summary>
internal sealed class NotificationConfigSection(NotificationDbContext db, NotificationEventCatalog catalog, IConfigRoleReferences roleReferences) : IConfigPackageSection
{
    public string Code => ConfigSections.Notifications;

    public int Order => 60;

    public string? IdentityOf(JsonObject content) => content["eventCode"]?.GetValue<string>();

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var rules = await db.ExecuteInTransactionAsync(token => db.Rules.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        var recipientsOf = rules.ToDictionary(rule => rule.Id, rule => NotificationRecipientWire.Deserialize(rule.Recipients));
        var roleIds = recipientsOf.Values.SelectMany(list => list).Where(item => item.RoleId is not null).Select(item => item.RoleId!.Value).Distinct().ToList();
        var references = await roleReferences.ToReferencesAsync(roleIds, cancellationToken).ConfigureAwait(false);

        var items = new List<ConfigItem>();
        foreach (var rule in rules.OrderBy(rule => rule.EventCode, StringComparer.Ordinal))
        {
            var warnings = new List<string>();
            var recipients = new JsonArray();
            foreach (var recipient in recipientsOf[rule.Id])
            {
                switch (recipient.Kind)
                {
                    case NotificationRecipientKind.Role when recipient.RoleId is { } roleId && references.TryGetValue(roleId, out var reference):
                        recipients.Add(new JsonObject { ["kind"] = "role", ["role"] = reference });
                        break;
                    case NotificationRecipientKind.Role:
                        warnings.Add("ui.ops.config_package.warning.role_missing");
                        break;
                    case NotificationRecipientKind.User:
                        warnings.Add("ui.ops.config_package.warning.recipient_users_not_portable");
                        break;
                    default:
                        recipients.Add(new JsonObject { ["kind"] = "owner" });
                        break;
                }
            }

            items.Add(new ConfigItem(
                rule.EventCode,
                rule.EventCode,
                new JsonObject { ["eventCode"] = rule.EventCode, ["isEnabled"] = rule.IsEnabled, ["recipients"] = recipients },
                warnings.Count == 0 ? null : [.. warnings.Distinct(StringComparer.Ordinal)]));
        }

        return items;
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        var references = items.SelectMany(item => item.Content["recipients"] as JsonArray ?? [])
            .Select(node => node?["role"]?.GetValue<string>()).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var resolved = await roleReferences.ResolveAsync(references, cancellationToken).ConfigureAwait(false);

        var warnings = new List<ConfigApplyWarning>();
        var prepared = new List<(string EventCode, bool IsEnabled, string Json)>();
        foreach (var item in items)
        {
            var eventCode = item.Content["eventCode"]?.GetValue<string>() ?? item.Key;
            if (catalog.Find(eventCode) is not { } definition)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            var dtos = new List<NotificationRecipientDto>();
            foreach (var node in item.Content["recipients"] as JsonArray ?? [])
            {
                var kind = node?["kind"]?.GetValue<string>() ?? string.Empty;
                if (kind == "role")
                {
                    if (node?["role"]?.GetValue<string>() is { } reference && resolved.TryGetValue(reference, out var roleId))
                    {
                        dtos.Add(new NotificationRecipientDto { Kind = "role", RoleId = roleId });
                    }
                    else
                    {
                        // 目标租户没有这个角色：少一个接收人，其余照常导入
                        warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.role_missing"));
                    }
                }
                else if (kind == "owner" && !definition.HasOwner)
                {
                    warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                }
                else
                {
                    dtos.Add(new NotificationRecipientDto { Kind = kind });
                }
            }

            var (recipients, errors) = NotificationRecipientWire.FromDtos(dtos, definition.HasOwner);
            if (errors.Count > 0)
            {
                return AppError.Validation(errors);
            }

            prepared.Add((eventCode, item.Content["isEnabled"]?.GetValue<bool>() ?? false, NotificationRecipientWire.Serialize(recipients)));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;
                var existing = await db.Rules.ToListAsync(token).ConfigureAwait(false);
                foreach (var (eventCode, isEnabled, json) in prepared)
                {
                    if (existing.Find(rule => rule.EventCode == eventCode) is { } rule)
                    {
                        rule.Update(isEnabled, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId);
                        updated++;
                    }
                    else
                    {
                        db.Rules.Add(NotificationRule.Create(eventCode, isEnabled, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId));
                        created++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
