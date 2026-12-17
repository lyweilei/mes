using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Approval.Domain;
using Platform.Kernel.Approval.Persistence;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Approval;

/// <summary>
/// 审批的提交与办理（F-K13）。每个操作一个事务：改实例与待办 → 执行业务模块的回调（通过 / 驳回 / 撤回后的状态动作）→ 一起保存；
/// 回调失败则审批操作整体不生效、可重试。找不到审批人时实例异常挂起（单据保持「审核中」），由 BE-207 通知与处理。
/// </summary>
internal sealed class ApprovalService(
    ApprovalDbContext db,
    ApprovalCatalog catalog,
    ApproverResolver resolver,
    IOrganizationDirectory organization,
    IPermissionService permissions,
    IEnumerable<IApprovalCallback> callbacks,
    IApprovalNotifier notifier,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IApprovalService
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<bool> IsEnabledAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (catalog.Find(objectCode) is null || !tenantContext.IsResolved)
        {
            return false;
        }

        var flow = await db.ExecuteInTransactionAsync(
            token => db.Flows.AsNoTracking().SingleOrDefaultAsync(item => item.ObjectCode == objectCode, token), cancellationToken).ConfigureAwait(false);
        return flow is { IsEnabled: true } && ApprovalWire.Deserialize(flow.Nodes).Count > 0;
    }

    public async Task<Result<ApprovalSubmitOutcome>> SubmitAsync(
        string objectCode, Guid recordId, string? recordLabel, Guid? departmentId, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } initiator)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is null)
        {
            return new AppError(ApprovalErrors.ObjectUnknown);
        }

        IReadOnlyCollection<Guid> newAssignees = [];
        var outcome = await db.ExecuteInTransactionAsync<(Result<ApprovalSubmitOutcome> Result, ApprovalInstance? Instance)>(
            async token =>
            {
                var flow = await db.Flows.AsNoTracking().SingleOrDefaultAsync(item => item.ObjectCode == objectCode, token).ConfigureAwait(false);
                var nodes = flow is { IsEnabled: true } ? ApprovalWire.Deserialize(flow.Nodes) : [];
                if (nodes.Count == 0)
                {
                    return (new AppError(ApprovalErrors.NotEnabled), null);
                }

                var active = await db.Instances
                    .AnyAsync(item => item.ObjectCode == objectCode && item.RecordId == recordId && (item.Status == ApprovalStatus.Pending || item.Status == ApprovalStatus.Suspended), token)
                    .ConfigureAwait(false);
                if (active)
                {
                    return (new AppError(ApprovalErrors.AlreadySubmitted), null);
                }

                var chosen = await ChooseDepartmentAsync(nodes, initiator, departmentId, token).ConfigureAwait(false);
                if (chosen.IsFailure)
                {
                    return (chosen.Error, null);
                }

                var now = timeProvider.GetUtcNow();
                var instance = ApprovalInstance.Create(objectCode, recordId, recordLabel, initiator, chosen.Value.DepartmentId, flow!.Nodes, now);
                db.Instances.Add(instance);

                var activated = await ActivateAsync(instance, nodes, 0, token).ConfigureAwait(false);
                if (activated.IsFailure)
                {
                    return (activated.Error, null);
                }

                newAssignees = NewAssignees();
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return (new ApprovalSubmitOutcome(instance.Id, instance.Status), instance);
            },
            cancellationToken).ConfigureAwait(false);

        await NotifyIfSuspendedAsync(outcome.Instance, cancellationToken).ConfigureAwait(false);
        if (outcome.Instance is { } submitted)
        {
            await notifier.NotifyTodoAsync(submitted.ObjectCode, submitted.RecordId, submitted.RecordLabel, newAssignees, cancellationToken).ConfigureAwait(false);
        }

        return outcome.Result;
    }

    public Task<Result> ApproveAsync(Guid taskId, string? comment, CancellationToken cancellationToken) =>
        ActOnTaskAsync(taskId, async (task, instance, nodes, token) =>
        {
            var now = timeProvider.GetUtcNow();
            task.Act(ApprovalTaskStatus.Approved, comment, now);

            var siblings = await db.Tasks.Where(item => item.InstanceId == instance.Id && item.NodeIndex == task.NodeIndex && item.Id != task.Id)
                .ToListAsync(token).ConfigureAwait(false);
            var anySign = nodes[task.NodeIndex].SignMode == ApprovalSignMode.Any;
            if (anySign)
            {
                CancelPending(siblings, now);
            }
            else if (siblings.Any(item => item.Status == ApprovalTaskStatus.Pending))
            {
                return Result.Ok(); // 会签：还有人没处理
            }

            return await ActivateAsync(instance, nodes, task.NodeIndex + 1, token).ConfigureAwait(false);
        }, cancellationToken);

    public Task<Result> RejectAsync(Guid taskId, string? comment, CancellationToken cancellationToken) =>
        ActOnTaskAsync(taskId, async (task, instance, _, token) =>
        {
            var now = timeProvider.GetUtcNow();
            task.Act(ApprovalTaskStatus.Rejected, comment, now);
            CancelPending(await db.Tasks.Where(item => item.InstanceId == instance.Id && item.Id != task.Id).ToListAsync(token).ConfigureAwait(false), now);
            instance.Reject(now);
            return await CallbackAsync(instance, (callback, context, ct) => callback.OnRejectedAsync(context, ct), token).ConfigureAwait(false);
        }, cancellationToken);

    public Task<Result> TransferAsync(Guid taskId, Guid? toUserId, string? comment, CancellationToken cancellationToken) =>
        ActOnTaskAsync(taskId, async (task, instance, _, token) =>
        {
            if (toUserId is not { } target || target == task.AssigneeId)
            {
                return new AppError(ApprovalErrors.TransferTargetInvalid);
            }

            var enabled = await organization.GetEnabledUserIdsAsync([target], token).ConfigureAwait(false);
            var taken = await db.Tasks.AnyAsync(
                item => item.InstanceId == instance.Id && item.NodeIndex == task.NodeIndex && item.AssigneeId == target && item.Status != ApprovalTaskStatus.Canceled && item.Status != ApprovalTaskStatus.Transferred,
                token).ConfigureAwait(false);
            if (!enabled.Contains(target) || taken)
            {
                return new AppError(ApprovalErrors.TransferTargetInvalid);
            }

            var now = timeProvider.GetUtcNow();
            task.Act(ApprovalTaskStatus.Transferred, comment, now);
            db.Tasks.Add(ApprovalTask.Create(instance.Id, task.NodeIndex, target, now, task.Id));
            return Result.Ok();
        }, cancellationToken);

    /// <summary>撤回：只有发起人，且首节点还没有人处理之前。</summary>
    public async Task<Result> WithdrawAsync(Guid instanceId, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        return await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                await LockInstanceAsync(instanceId, token).ConfigureAwait(false);
                var instance = await db.Instances.SingleOrDefaultAsync(item => item.Id == instanceId && item.InitiatorId == user, token).ConfigureAwait(false);
                if (instance is null)
                {
                    return AppError.NotFound();
                }

                var tasks = await db.Tasks.Where(item => item.InstanceId == instance.Id).ToListAsync(token).ConfigureAwait(false);
                var processed = tasks.Any(item => item.Status is ApprovalTaskStatus.Approved or ApprovalTaskStatus.Rejected or ApprovalTaskStatus.Transferred);
                if (!instance.IsActive || instance.CurrentNode != 0 || processed)
                {
                    return new AppError(ApprovalErrors.CannotWithdraw);
                }

                var now = timeProvider.GetUtcNow();
                CancelPending(tasks, now);
                instance.Withdraw(now);
                var called = await CallbackAsync(instance, (callback, context, ct) => callback.OnWithdrawnAsync(context, ct), token).ConfigureAwait(false);
                if (called.IsFailure)
                {
                    return called;
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            result => result.IsSuccess, // 失败（含业务回调失败）整体回滚，包括回调里其他模块已写入的数据
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ApprovalPage<ApprovalTaskDto>>> ListTasksAsync(bool pending, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        if (!ApprovalCursor.TryParse(cursor, out var after))
        {
            return AppError.Validation(FieldError.Validation("cursor", "validation.option_invalid"));
        }

        var take = ApprovalCursor.PageSize(limit);
        return await db.ExecuteInTransactionAsync<Result<ApprovalPage<ApprovalTaskDto>>>(
            async token =>
            {
                var query = db.Tasks.AsNoTracking().Where(item => item.AssigneeId == user);
                if (after is { } position)
                {
                    // 时间 + ID 组合的游标：时间相同时按 ID 继续，不丢不重
                    query = query.Where(item => item.CreatedAt < position.At || (item.CreatedAt == position.At && item.Id.CompareTo(position.Id) < 0));
                }

                query = pending
                    ? query.Where(item => item.Status == ApprovalTaskStatus.Pending)
                    : query.Where(item => item.Status != ApprovalTaskStatus.Pending && item.Status != ApprovalTaskStatus.Canceled);
                var rows = await (
                        from task in query
                        join instance in db.Instances.AsNoTracking() on task.InstanceId equals instance.Id
                        orderby task.CreatedAt descending, task.Id descending
                        select new { Task = task, Instance = instance })
                    .Take(take + 1).ToListAsync(token).ConfigureAwait(false);
                return Result.Ok(ApprovalCursor.ToPage(rows, take, row => (row.Task.CreatedAt, row.Task.Id), rows => rows.Select(row => new ApprovalTaskDto
                {
                    Id = row.Task.Id,
                    InstanceId = row.Instance.Id,
                    ObjectCode = row.Instance.ObjectCode,
                    RecordId = row.Instance.RecordId,
                    RecordLabel = row.Instance.RecordLabel,
                    InitiatorId = row.Instance.InitiatorId,
                    NodeIndex = row.Task.NodeIndex,
                    Status = row.Task.Status,
                    CreatedAt = row.Task.CreatedAt,
                    ActedAt = row.Task.ActedAt,
                })));
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ApprovalPage<ApprovalInstanceSummaryDto>>> ListStartedAsync(int? limit, string? cursor, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        if (!ApprovalCursor.TryParse(cursor, out var after))
        {
            return AppError.Validation(FieldError.Validation("cursor", "validation.option_invalid"));
        }

        var take = ApprovalCursor.PageSize(limit);
        var rows = await db.ExecuteInTransactionAsync(
            token =>
            {
                var query = db.Instances.AsNoTracking().Where(item => item.InitiatorId == user);
                if (after is { } position)
                {
                    query = query.Where(item => item.SubmittedAt < position.At || (item.SubmittedAt == position.At && item.Id.CompareTo(position.Id) < 0));
                }

                return LoadWithProcessedAsync(query.OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.Id).Take(take + 1), token);
            },
            cancellationToken).ConfigureAwait(false);
        return Result.Ok(ApprovalCursor.ToPage(rows, take, row => (row.Instance.SubmittedAt, row.Instance.Id), items => items.Select(row => ToSummary(row.Instance, row.Processed))));
    }

    private sealed record InstanceRow(ApprovalInstance Instance, bool Processed);

    /// <summary>读一页实例，并标出各自是否已有人处理过任务（决定能否撤回，与 <see cref="WithdrawAsync"/> 的判断一致）。</summary>
    private async Task<List<InstanceRow>> LoadWithProcessedAsync(IQueryable<ApprovalInstance> query, CancellationToken token)
    {
        var instances = await query.ToListAsync(token).ConfigureAwait(false);
        var ids = instances.Select(item => item.Id).ToList();
        var processedIds = await db.Tasks.AsNoTracking()
            .Where(task => ids.Contains(task.InstanceId)
                && (task.Status == ApprovalTaskStatus.Approved || task.Status == ApprovalTaskStatus.Rejected || task.Status == ApprovalTaskStatus.Transferred))
            .Select(task => task.InstanceId)
            .Distinct()
            .ToListAsync(token)
            .ConfigureAwait(false);
        var processed = processedIds.ToHashSet();
        return instances.Select(item => new InstanceRow(item, processed.Contains(item.Id))).ToList();
    }

    private static ApprovalInstanceSummaryDto ToSummary(ApprovalInstance item, bool processed) => new()
    {
        Id = item.Id,
        ObjectCode = item.ObjectCode,
        RecordId = item.RecordId,
        RecordLabel = item.RecordLabel,
        Status = item.Status,
        InitiatorId = item.InitiatorId,
        CurrentNode = item.CurrentNode,
        HasProcessedTask = processed,
        SuspendReason = ReasonOf(item),
        SubmittedAt = item.SubmittedAt,
        FinishedAt = item.FinishedAt,
    };

    /// <summary>异常挂起的流程（管理员处理列表，BE-207）。</summary>
    public async Task<Result<ApprovalPage<ApprovalInstanceSummaryDto>>> ListSuspendedAsync(int? limit, string? cursor, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (!ApprovalCursor.TryParse(cursor, out var after))
        {
            return AppError.Validation(FieldError.Validation("cursor", "validation.option_invalid"));
        }

        var take = ApprovalCursor.PageSize(limit);
        var rows = await db.ExecuteInTransactionAsync(
            token =>
            {
                var query = db.Instances.AsNoTracking().Where(item => item.Status == ApprovalStatus.Suspended);
                if (after is { } position)
                {
                    // 最早挂起的在前（升序）
                    query = query.Where(item => item.SubmittedAt > position.At || (item.SubmittedAt == position.At && item.Id.CompareTo(position.Id) > 0));
                }

                return LoadWithProcessedAsync(query.OrderBy(item => item.SubmittedAt).ThenBy(item => item.Id).Take(take + 1), token);
            },
            cancellationToken).ConfigureAwait(false);
        return Result.Ok(ApprovalCursor.ToPage(rows, take, row => (row.Instance.SubmittedAt, row.Instance.Id), items => items.Select(row => ToSummary(row.Instance, row.Processed))));
    }

    /// <summary>
    /// 管理员把异常挂起的流程打回发起人（F-K13）：流程结束（<c>returned</c>），单据经回调回到发起人，发起人修正后重新提交，从头审核。
    /// 操作人与状态变更由实例上的 <c>[Audited]</c> 记入操作日志。
    /// </summary>
    public Task<Result> ReturnToInitiatorAsync(Guid instanceId, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                await LockInstanceAsync(instanceId, token).ConfigureAwait(false);
                var instance = await db.Instances.SingleOrDefaultAsync(item => item.Id == instanceId, token).ConfigureAwait(false);
                if (instance is null)
                {
                    return AppError.NotFound();
                }

                if (instance.Status != ApprovalStatus.Suspended)
                {
                    return new AppError(ApprovalErrors.InstanceNotActive);
                }

                var now = timeProvider.GetUtcNow();
                CancelPending(await db.Tasks.Where(item => item.InstanceId == instance.Id).ToListAsync(token).ConfigureAwait(false), now);
                instance.Return(now);
                var called = await CallbackAsync(instance, (callback, context, ct) => callback.OnRejectedAsync(context, ct), token).ConfigureAwait(false);
                if (called.IsFailure)
                {
                    return called;
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok();
            },
            result => result.IsSuccess, // 失败（含业务回调失败）整体回滚，包括回调里其他模块已写入的数据
            cancellationToken);

    private static ApprovalSuspendReasonDto? ReasonOf(ApprovalInstance instance) =>
        instance.SuspendReason is { } key
            ? new ApprovalSuspendReasonDto(key, instance.SuspendArgs is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : JsonSerializer.Deserialize<Dictionary<string, string>>(instance.SuspendArgs, _json) ?? [])
            : null;

    private async Task NotifyIfSuspendedAsync(ApprovalInstance? instance, CancellationToken cancellationToken)
    {
        if (instance is not { Status: ApprovalStatus.Suspended, SuspendReason: { } key })
        {
            return;
        }

        var args = ReasonOf(instance)!.Args;
        await notifier.NotifySuspendedAsync(instance.ObjectCode, instance.RecordId, instance.RecordLabel, instance.Id, key, args, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>审批进度：发起人、经手人，或有 <c>kernel.approval.view</c> 权限的人可看，其余按不存在处理。</summary>
    public async Task<Result<ApprovalInstanceDto>> GetAsync(Guid instanceId, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        // 处理异常挂起流程的管理员（manage）要看进度才能判断原因，与 view 相互独立，所以两者任一即可看全部
        var granted = await permissions.GetAsync(cancellationToken).ConfigureAwait(false);
        var canViewAll = granted.Has(KernelPermissions.ApprovalView) || granted.Has(KernelPermissions.ApprovalManage);
        return await db.ExecuteInTransactionAsync<Result<ApprovalInstanceDto>>(
            async token =>
            {
                var instance = await db.Instances.AsNoTracking().SingleOrDefaultAsync(item => item.Id == instanceId, token).ConfigureAwait(false);
                if (instance is null)
                {
                    return AppError.NotFound();
                }

                var tasks = await db.Tasks.AsNoTracking().Where(item => item.InstanceId == instance.Id).OrderBy(item => item.CreatedAt).ToListAsync(token).ConfigureAwait(false);
                if (!canViewAll && instance.InitiatorId != user && tasks.All(item => item.AssigneeId != user))
                {
                    return AppError.NotFound();
                }

                var nodes = ApprovalWire.Deserialize(instance.Nodes);
                return new ApprovalInstanceDto
                {
                    Id = instance.Id,
                    ObjectCode = instance.ObjectCode,
                    RecordId = instance.RecordId,
                    RecordLabel = instance.RecordLabel,
                    InitiatorId = instance.InitiatorId,
                    DepartmentId = instance.DepartmentId,
                    Status = instance.Status,
                    CurrentNode = instance.CurrentNode,
                    SuspendReason = ReasonOf(instance),
                    SubmittedAt = instance.SubmittedAt,
                    FinishedAt = instance.FinishedAt,
                    Nodes = [.. nodes.Select((node, index) => new ApprovalNodeProgressDto
                    {
                        Index = index,
                        Kind = ApprovalWire.KindToWire(node.Kind),
                        SignMode = ApprovalWire.SignModeToWire(node.SignMode),
                        Tasks = [.. tasks.Where(item => item.NodeIndex == index).Select(item => new ApprovalTaskProgressDto
                        {
                            Id = item.Id,
                            AssigneeId = item.AssigneeId,
                            Status = item.Status,
                            Comment = item.Comment,
                            ActedAt = item.ActedAt,
                        })],
                    })],
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    private delegate Task<Result> TaskAction(ApprovalTask task, ApprovalInstance instance, IReadOnlyList<ApprovalNode> nodes, CancellationToken cancellationToken);

    /// <summary>对实例行加排他行锁（事务内，提交或回滚时释放）；行级安全保证只能锁到本租户的实例。必须在读取实例与其待办<b>之前</b>调用。</summary>
    private Task<int> LockInstanceAsync(Guid instanceId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"select 1 from kernel.approval_instance where id = {instanceId} for update", cancellationToken);

    /// <summary>办理待办的公共前置：待办必须属于当前用户且待处理，流程必须在进行中（审批中）。</summary>
    private async Task<Result> ActOnTaskAsync(Guid taskId, TaskAction action, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        ApprovalInstance? suspended = null;
        ApprovalInstance? todoFor = null;
        IReadOnlyCollection<Guid> newAssignees = [];
        var acted = await db.ExecuteInTransactionAsync<Result>(
            async token =>
            {
                // 先不跟踪地取出所属实例，对实例行加锁后再读取待办与同级待办：同一实例的办理串行，
                // 避免会签的最后两人同时同意时各自都看到对方未处理而没有人推进流程。
                var instanceId = await db.Tasks.AsNoTracking().Where(item => item.Id == taskId).Select(item => (Guid?)item.InstanceId).SingleOrDefaultAsync(token).ConfigureAwait(false);
                if (instanceId is not { } lockedInstanceId)
                {
                    return AppError.NotFound();
                }

                await LockInstanceAsync(lockedInstanceId, token).ConfigureAwait(false);
                var task = await db.Tasks.SingleOrDefaultAsync(item => item.Id == taskId, token).ConfigureAwait(false);
                if (task is null)
                {
                    return AppError.NotFound();
                }

                if (task.AssigneeId != user || task.Status != ApprovalTaskStatus.Pending)
                {
                    return new AppError(ApprovalErrors.NotCurrentApprover);
                }

                var instance = await db.Instances.SingleAsync(item => item.Id == task.InstanceId, token).ConfigureAwait(false);
                if (instance.Status != ApprovalStatus.Pending)
                {
                    return new AppError(ApprovalErrors.InstanceNotActive);
                }

                var result = await action(task, instance, ApprovalWire.Deserialize(instance.Nodes), token).ConfigureAwait(false);
                if (result.IsFailure)
                {
                    return result;
                }

                todoFor = instance;
                newAssignees = NewAssignees();
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                suspended = instance.Status == ApprovalStatus.Suspended ? instance : null;
                return Result.Ok();
            },
            result => result.IsSuccess, // 失败（含业务回调失败）整体回滚，包括回调里其他模块已写入的数据
            cancellationToken).ConfigureAwait(false);
        await NotifyIfSuspendedAsync(suspended, cancellationToken).ConfigureAwait(false);
        if (acted.IsSuccess && todoFor is not null)
        {
            await notifier.NotifyTodoAsync(todoFor.ObjectCode, todoFor.RecordId, todoFor.RecordLabel, newAssignees, cancellationToken).ConfigureAwait(false);
        }

        return acted;
    }

    /// <summary>从 <paramref name="index"/> 节点开始激活：解析审批人并生成待办；越过最后一个节点即审批通过。找不到审批人则挂起。</summary>
    private async Task<Result> ActivateAsync(ApprovalInstance instance, IReadOnlyList<ApprovalNode> nodes, int index, CancellationToken cancellationToken)
    {
        if (index >= nodes.Count)
        {
            instance.Approve(timeProvider.GetUtcNow());
            return await CallbackAsync(instance, (callback, context, ct) => callback.OnApprovedAsync(context, ct), cancellationToken).ConfigureAwait(false);
        }

        var resolved = await resolver.ResolveAsync(nodes[index], instance.InitiatorId, instance.DepartmentId, cancellationToken).ConfigureAwait(false);
        if (resolved.Failure is { } failure)
        {
            instance.Suspend(index, failure.Key, failure.Args.Count == 0 ? null : JsonSerializer.Serialize(failure.Args, _json));
            return Result.Ok();
        }

        instance.MoveTo(index);
        var now = timeProvider.GetUtcNow();
        foreach (var assignee in resolved.UserIds)
        {
            db.Tasks.Add(ApprovalTask.Create(instance.Id, index, assignee, now));
        }

        return Result.Ok();
    }

    private async Task<Result<DepartmentChoice>> ChooseDepartmentAsync(IReadOnlyList<ApprovalNode> nodes, Guid initiator, Guid? requested, CancellationToken cancellationToken)
    {
        var needsDepartment = nodes.Any(node => node.Kind == ApprovalNodeKind.Superior || (node.Kind == ApprovalNodeKind.DepartmentLeader && node.DepartmentId is null));
        var own = await organization.GetUserDepartmentIdsAsync(initiator, cancellationToken).ConfigureAwait(false);

        if (requested is { } id)
        {
            if (!own.Contains(id))
            {
                return new AppError(ApprovalErrors.DepartmentInvalid);
            }

            return new DepartmentChoice(id);
        }

        if (!needsDepartment || own.Count == 0)
        {
            return new DepartmentChoice(null); // 没有部门时按流程挂起处理（找不到审批人）
        }

        if (own.Count == 1)
        {
            return new DepartmentChoice(own.Single());
        }

        return new AppError(ApprovalErrors.DepartmentRequired);
    }

    /// <summary>本次操作新产生的待办的审批人（保存前读取变更跟踪器）。</summary>
    private IReadOnlyCollection<Guid> NewAssignees() =>
        [.. db.ChangeTracker.Entries<ApprovalTask>().Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity.AssigneeId).Distinct()];

    private readonly record struct DepartmentChoice(Guid? DepartmentId);

    private static void CancelPending(IEnumerable<ApprovalTask> tasks, DateTimeOffset now)
    {
        foreach (var task in tasks.Where(item => item.Status == ApprovalTaskStatus.Pending))
        {
            task.Act(ApprovalTaskStatus.Canceled, null, now);
        }
    }

    private Task<Result> CallbackAsync(
        ApprovalInstance instance, Func<IApprovalCallback, ApprovalCallbackContext, CancellationToken, Task<Result>> invoke, CancellationToken cancellationToken)
    {
        var callback = callbacks.FirstOrDefault(item => item.ObjectCode == instance.ObjectCode);
        return callback is null
            ? throw new InvalidOperationException($"审批对象 {instance.ObjectCode} 没有注册 IApprovalCallback。")
            : invoke(callback, new ApprovalCallbackContext(instance.ObjectCode, instance.RecordId, instance.InitiatorId, instance.Id), cancellationToken);
    }
}
