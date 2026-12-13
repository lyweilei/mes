using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Approval.Domain;
using Platform.Kernel.Approval.Persistence;
using Platform.Kernel.Errors;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Approval;

/// <summary>全部模块声明的审批对象。</summary>
internal sealed class ApprovalCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, ApprovalObjectDefinition> _items = modules.Modules
        .SelectMany(module => module.ApprovalObjects)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public IReadOnlyCollection<ApprovalObjectDefinition> Items => _items.Values;

    public ApprovalObjectDefinition? Find(string objectCode) => _items.GetValueOrDefault(objectCode);
}

/// <summary>审批流配置用例（F-K13）：读取、保存各对象的流程与租户开关。</summary>
internal sealed class ApprovalFlowService(
    ApprovalDbContext db,
    ApprovalCatalog catalog,
    ITenantContext tenantContext,
    IRoleDirectory roles,
    TimeProvider timeProvider)
{
    public async Task<Result<IReadOnlyList<ApprovalFlowDto>>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var stored = await db.ExecuteInTransactionAsync(token => db.Flows.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<ApprovalFlowDto>>([.. catalog.Items.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)
            .Select(item => ToDto(item, stored.Find(flow => flow.ObjectCode == item.ObjectCode)))]);
    }

    public async Task<Result<ApprovalFlowDto>> GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition)
        {
            return new AppError(ApprovalErrors.ObjectUnknown);
        }

        var flow = await db.ExecuteInTransactionAsync(
            token => db.Flows.AsNoTracking().SingleOrDefaultAsync(item => item.ObjectCode == objectCode, token), cancellationToken).ConfigureAwait(false);
        return ToDto(definition, flow);
    }

    public async Task<Result<ApprovalFlowDto>> SaveAsync(string objectCode, SaveApprovalFlowRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition)
        {
            return new AppError(ApprovalErrors.ObjectUnknown);
        }

        var (nodes, errors) = ApprovalWire.FromDtos(request.Nodes);
        var fieldErrors = errors.ToList();
        if (request.IsEnabled && nodes.Count == 0)
        {
            return new AppError(ApprovalErrors.FlowInvalid);
        }

        // 角色必须存在；指定用户 / 部门的有效性在办理时按停用处理（挂起），配置时不卡死
        var roleIds = nodes.Where(node => node.RoleId is not null).Select(node => node.RoleId!.Value).Distinct().ToList();
        if (roleIds.Count > 0)
        {
            var existing = await roles.GetExistingRoleIdsAsync(roleIds, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].RoleId is { } roleId && !existing.Contains(roleId))
                {
                    fieldErrors.Add(FieldError.Validation($"nodes[{i}].roleId", "validation.reference_invalid"));
                }
            }
        }

        if (fieldErrors.Count > 0)
        {
            return AppError.Validation(fieldErrors);
        }

        var json = ApprovalWire.Serialize(nodes);
        try
        {
            return await db.ExecuteInTransactionAsync<Result<ApprovalFlowDto>>(
                async token =>
                {
                    var flow = await db.Flows.SingleOrDefaultAsync(item => item.ObjectCode == objectCode, token).ConfigureAwait(false);
                    var now = timeProvider.GetUtcNow();
                    if (flow is null)
                    {
                        flow = ApprovalFlow.Create(objectCode, request.IsEnabled, json, now, tenantContext.UserId);
                        db.Flows.Add(flow);
                    }
                    else
                    {
                        if (request.Version is not { } version)
                        {
                            return AppError.Validation(FieldError.Validation("version", "validation.required"));
                        }

                        flow.Update(request.IsEnabled, json, now, tenantContext.UserId);
                        db.ExpectVersion(flow, version);
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(definition, flow);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException) when (request.Version is null)
        {
            throw new ConcurrencyConflictException($"审批流 {objectCode} 已被他人保存。");
        }
    }

    private static ApprovalFlowDto ToDto(ApprovalObjectDefinition definition, ApprovalFlow? flow) => new()
    {
        ObjectCode = definition.ObjectCode,
        NameKey = definition.NameKey,
        IsEnabled = flow?.IsEnabled ?? false,
        Nodes = flow is null ? [] : [.. ApprovalWire.Deserialize(flow.Nodes).Select(ApprovalWire.ToDto)],
        IsConfigured = flow is not null,
        Version = flow is null ? null : flow.Version,
    };
}
