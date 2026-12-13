using Platform.Kernel.Permissions;

namespace Platform.Kernel.Approval;

/// <summary>找不到审批人的原因：<see cref="Key"/> 对应资源键 <c>ui.kernel.approval.reason.{Key}</c>。</summary>
internal sealed record SuspendReason(string Key, IReadOnlyDictionary<string, string> Args)
{
    public const string InitiatorNoDepartment = "initiator_no_department";
    public const string DepartmentMissing = "department_missing";
    public const string NoLeader = "department_no_leader";
    public const string LeaderDisabled = "leader_disabled";
    public const string TopReached = "top_reached";
    public const string RoleEmpty = "role_empty";
    public const string UsersDisabled = "users_disabled";

    private static readonly IReadOnlyDictionary<string, string> _noArgs = new Dictionary<string, string>(StringComparer.Ordinal);

    public static SuspendReason Of(string key) => new(key, _noArgs);

    public static SuspendReason Of(string key, string department) =>
        new(key, new Dictionary<string, string>(StringComparer.Ordinal) { ["department"] = department });
}

/// <summary>解析结果：成功时 <see cref="UserIds"/> 非空，失败时有 <see cref="Failure"/>。</summary>
internal sealed record ResolvedApprovers(IReadOnlyList<Guid> UserIds, SuspendReason? Failure)
{
    public static ResolvedApprovers Found(IReadOnlyList<Guid> userIds) => new(userIds, null);

    public static ResolvedApprovers Missing(SuspendReason reason) => new([], reason);
}

/// <summary>
/// 按节点类型解析审批人（PRD F-K13）。找不到时不跳过、不转交，返回原因，由调用方把流程异常挂起。
/// 「上级」从发起部门起逐级向上数负责人：发起人本人或已计入的负责人被跳过继续向上；
/// 途中遇到没有负责人 / 负责人已停用的部门、或到顶级部门仍不足级数，都算找不到。
/// </summary>
internal sealed class ApproverResolver(IOrganizationDirectory organization, IRoleDirectory roles)
{
    public async Task<ResolvedApprovers> ResolveAsync(ApprovalNode node, Guid initiatorId, Guid? departmentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);

        switch (node.Kind)
        {
            case ApprovalNodeKind.User:
                return await EnabledOnlyAsync(node.UserIds, SuspendReason.UsersDisabled, cancellationToken).ConfigureAwait(false);

            case ApprovalNodeKind.Role:
                var members = await roles.GetRoleUserIdsAsync(node.RoleId ?? Guid.Empty, cancellationToken).ConfigureAwait(false);
                if (members.Count == 0)
                {
                    return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.RoleEmpty));
                }

                return await EnabledOnlyAsync([.. members], SuspendReason.RoleEmpty, cancellationToken).ConfigureAwait(false);

            case ApprovalNodeKind.DepartmentLeader:
                return await LeaderOfAsync(node.DepartmentId ?? departmentId, cancellationToken).ConfigureAwait(false);

            case ApprovalNodeKind.Superior:
                return await SuperiorAsync(node.Level ?? 1, initiatorId, departmentId, cancellationToken).ConfigureAwait(false);

            default:
                throw new ArgumentOutOfRangeException(nameof(node));
        }
    }

    private async Task<ResolvedApprovers> EnabledOnlyAsync(IReadOnlyCollection<Guid> userIds, string emptyReason, CancellationToken cancellationToken)
    {
        var enabled = await organization.GetEnabledUserIdsAsync(userIds, cancellationToken).ConfigureAwait(false);
        var ordered = userIds.Distinct().Where(enabled.Contains).ToList();
        return ordered.Count == 0 ? ResolvedApprovers.Missing(SuspendReason.Of(emptyReason)) : ResolvedApprovers.Found(ordered);
    }

    private async Task<ResolvedApprovers> LeaderOfAsync(Guid? departmentId, CancellationToken cancellationToken)
    {
        if (departmentId is not { } id)
        {
            return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.InitiatorNoDepartment));
        }

        var department = await organization.GetDepartmentAsync(id, cancellationToken).ConfigureAwait(false);
        if (department is null)
        {
            return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.DepartmentMissing));
        }

        var leader = await EnabledLeaderAsync(department, cancellationToken).ConfigureAwait(false);
        return leader.IsFailure ? ResolvedApprovers.Missing(leader.Reason!) : ResolvedApprovers.Found([leader.UserId]);
    }

    private async Task<ResolvedApprovers> SuperiorAsync(int level, Guid initiatorId, Guid? departmentId, CancellationToken cancellationToken)
    {
        if (departmentId is not { } start)
        {
            return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.InitiatorNoDepartment));
        }

        var picked = new List<Guid>();
        var visited = new HashSet<Guid>();
        Guid? current = start;
        while (current is { } id)
        {
            // 库中出现环时不死循环
            if (!visited.Add(id))
            {
                return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.TopReached));
            }

            var department = await organization.GetDepartmentAsync(id, cancellationToken).ConfigureAwait(false);
            if (department is null)
            {
                return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.DepartmentMissing));
            }

            var leader = await EnabledLeaderAsync(department, cancellationToken).ConfigureAwait(false);
            if (leader.IsFailure)
            {
                return ResolvedApprovers.Missing(leader.Reason!);
            }

            if (leader.UserId != initiatorId && !picked.Contains(leader.UserId))
            {
                picked.Add(leader.UserId);
                if (picked.Count == level)
                {
                    return ResolvedApprovers.Found([leader.UserId]);
                }
            }

            current = department.ParentId;
        }

        return ResolvedApprovers.Missing(SuspendReason.Of(SuspendReason.TopReached));
    }

    private async Task<(bool IsFailure, Guid UserId, SuspendReason? Reason)> EnabledLeaderAsync(DepartmentInfo department, CancellationToken cancellationToken)
    {
        if (department.LeaderUserId is not { } leaderId)
        {
            return (true, Guid.Empty, SuspendReason.Of(SuspendReason.NoLeader, department.Name));
        }

        var enabled = await organization.GetEnabledUserIdsAsync([leaderId], cancellationToken).ConfigureAwait(false);
        return enabled.Contains(leaderId)
            ? (false, leaderId, null)
            : (true, Guid.Empty, SuspendReason.Of(SuspendReason.LeaderDisabled, department.Name));
    }
}
