using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Approval.Domain;
using Platform.Kernel.Approval.Persistence;
using Platform.Kernel.ConfigPackages;

namespace Platform.Kernel.Approval;

/// <summary>
/// 配置包的「审批流」分区（BE-406）：每个已配置的对象一条（开关 + 节点）。角色节点用可移植的角色引用；
/// 指定用户 / 指定部门是租户自己的人和组织，不进配置包——含「指定用户」节点的流程无法移植，导出时带提示，导入时跳过。
/// </summary>
internal sealed class ApprovalConfigSection(ApprovalDbContext db, ApprovalCatalog catalog, IConfigRoleReferences roleReferences) : IConfigPackageSection
{
    public string Code => ConfigSections.Approval;

    public int Order => 50;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>();

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var flows = await db.ExecuteInTransactionAsync(token => db.Flows.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        var nodesOf = flows.ToDictionary(flow => flow.Id, flow => ApprovalWire.Deserialize(flow.Nodes));
        var roleIds = nodesOf.Values.SelectMany(nodes => nodes).Where(node => node.RoleId is not null).Select(node => node.RoleId!.Value).Distinct().ToList();
        var references = await roleReferences.ToReferencesAsync(roleIds, cancellationToken).ConfigureAwait(false);

        var items = new List<ConfigItem>();
        foreach (var flow in flows.OrderBy(flow => flow.ObjectCode, StringComparer.Ordinal))
        {
            var warnings = new List<string>();
            var nodes = new JsonArray();
            foreach (var node in nodesOf[flow.Id])
            {
                var json = new JsonObject
                {
                    ["kind"] = ApprovalWire.KindToWire(node.Kind),
                    ["signMode"] = ApprovalWire.SignModeToWire(node.SignMode),
                };
                switch (node.Kind)
                {
                    case ApprovalNodeKind.User:
                        warnings.Add("ui.ops.config_package.warning.approval_users_not_portable");
                        break;
                    case ApprovalNodeKind.Role when node.RoleId is { } roleId && references.TryGetValue(roleId, out var reference):
                        json["role"] = reference;
                        break;
                    case ApprovalNodeKind.Role:
                        warnings.Add("ui.ops.config_package.warning.role_missing");
                        break;
                    case ApprovalNodeKind.Superior:
                        json["level"] = node.Level ?? 1;
                        break;
                    case ApprovalNodeKind.DepartmentLeader when node.DepartmentId is not null:
                        // 保留「指定了具体部门」的标记：没有它，导入后会被当成「发起人所在部门」，悄悄改变审批路由
                        json["departmentFixed"] = true;
                        warnings.Add("ui.ops.config_package.warning.department_not_portable");
                        break;
                }

                nodes.Add(json);
            }

            items.Add(new ConfigItem(
                flow.ObjectCode,
                flow.ObjectCode,
                new JsonObject { ["objectCode"] = flow.ObjectCode, ["isEnabled"] = flow.IsEnabled, ["nodes"] = nodes },
                warnings.Count == 0 ? null : [.. warnings.Distinct(StringComparer.Ordinal)]));
        }

        return items;
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        var references = items.SelectMany(item => item.Content["nodes"] as JsonArray ?? [])
            .Select(node => node?["role"]?.GetValue<string>()).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var resolved = await roleReferences.ResolveAsync(references, cancellationToken).ConfigureAwait(false);

        var warnings = new List<ConfigApplyWarning>();
        var prepared = new List<(string ObjectCode, bool IsEnabled, string Json)>();
        foreach (var item in items)
        {
            var objectCode = item.Content["objectCode"]?.GetValue<string>() ?? item.Key;
            if (catalog.Find(objectCode) is null)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            var dtos = new List<ApprovalNodeDto>();
            var portable = true;
            foreach (var node in item.Content["nodes"] as JsonArray ?? [])
            {
                var kind = node?["kind"]?.GetValue<string>() ?? string.Empty;
                Guid? roleId = null;
                if (kind == "role")
                {
                    if (node?["role"]?.GetValue<string>() is { } reference && resolved.TryGetValue(reference, out var id))
                    {
                        roleId = id;
                    }
                    else
                    {
                        portable = false;
                    }
                }

                // 指定用户、指定具体部门的节点没有可用的审批人，只能整条跳过
                portable &= kind != "user" && node?["departmentFixed"]?.GetValue<bool>() != true;
                dtos.Add(new ApprovalNodeDto
                {
                    Kind = kind,
                    SignMode = node?["signMode"]?.GetValue<string>(),
                    RoleId = roleId,
                    Level = node?["level"]?.GetValue<int>(),
                });
            }

            if (!portable)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.approval_skipped"));
                continue;
            }

            var (nodes, errors) = ApprovalWire.FromDtos(dtos);
            var isEnabled = item.Content["isEnabled"]?.GetValue<bool>() ?? false;
            if (errors.Count > 0)
            {
                return AppError.Validation(errors);
            }

            if (isEnabled && nodes.Count == 0)
            {
                return new AppError(ApprovalErrors.FlowInvalid);
            }

            prepared.Add((objectCode, isEnabled, ApprovalWire.Serialize(nodes)));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;
                var existing = await db.Flows.ToListAsync(token).ConfigureAwait(false);
                foreach (var (objectCode, isEnabled, json) in prepared)
                {
                    if (existing.Find(flow => flow.ObjectCode == objectCode) is { } flow)
                    {
                        flow.Update(isEnabled, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId);
                        updated++;
                    }
                    else
                    {
                        db.Flows.Add(ApprovalFlow.Create(objectCode, isEnabled, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId));
                        created++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
