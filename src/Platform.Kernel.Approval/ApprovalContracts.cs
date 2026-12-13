namespace Platform.Kernel.Approval;

/// <summary>审批节点（接口形态）。<see cref="Kind"/>：<c>user</c> / <c>role</c> / <c>superior</c> / <c>department_leader</c>；<see cref="SignMode"/>：<c>all</c>（会签）/ <c>any</c>（或签）。</summary>
public sealed record ApprovalNodeDto
{
    public string? Kind { get; init; }

    public string? SignMode { get; init; }

    public IReadOnlyList<Guid>? UserIds { get; init; }

    public Guid? RoleId { get; init; }

    public int? Level { get; init; }

    public Guid? DepartmentId { get; init; }
}

/// <summary>可配置审批流的对象及其流程。</summary>
public sealed record ApprovalFlowDto
{
    public required string ObjectCode { get; init; }

    /// <summary>对象显示名资源键。</summary>
    public required string NameKey { get; init; }

    public required bool IsEnabled { get; init; }

    public required IReadOnlyList<ApprovalNodeDto> Nodes { get; init; }

    /// <summary>租户是否保存过流程。</summary>
    public required bool IsConfigured { get; init; }

    /// <summary>已保存过的流程的版本，修改时带回。</summary>
    public long? Version { get; init; }
}

public sealed record SaveApprovalFlowRequest
{
    public bool IsEnabled { get; init; }

    public IReadOnlyList<ApprovalNodeDto>? Nodes { get; init; }

    /// <summary>已保存过的流程必填（乐观并发）。</summary>
    public long? Version { get; init; }
}

/// <summary>办理动作的附言。</summary>
public sealed record ApprovalActionRequest
{
    public string? Comment { get; init; }
}

public sealed record TransferApprovalRequest
{
    public Guid? ToUserId { get; init; }

    public string? Comment { get; init; }
}

/// <summary>待办 / 已办列表项。</summary>
public sealed record ApprovalTaskDto
{
    public required Guid Id { get; init; }

    public required Guid InstanceId { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    public required Guid InitiatorId { get; init; }

    public required int NodeIndex { get; init; }

    /// <summary>待办状态：<c>pending</c> / <c>approved</c> / <c>rejected</c> / <c>transferred</c> / <c>canceled</c>。</summary>
    public required string Status { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ActedAt { get; init; }
}

/// <summary>我发起的审批列表项。</summary>
public sealed record ApprovalInstanceSummaryDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    /// <summary><c>pending</c> / <c>approved</c> / <c>rejected</c> / <c>withdrawn</c> / <c>suspended</c> / <c>returned</c>。</summary>
    public required string Status { get; init; }

    public required Guid InitiatorId { get; init; }

    public required int CurrentNode { get; init; }

    /// <summary>异常挂起的原因；未挂起为空。</summary>
    public ApprovalSuspendReasonDto? SuspendReason { get; init; }

    public required DateTimeOffset SubmittedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}

public sealed record ApprovalTaskProgressDto
{
    public required Guid Id { get; init; }

    public required Guid AssigneeId { get; init; }

    public required string Status { get; init; }

    public string? Comment { get; init; }

    public DateTimeOffset? ActedAt { get; init; }
}

public sealed record ApprovalNodeProgressDto
{
    public required int Index { get; init; }

    public required string Kind { get; init; }

    public required string SignMode { get; init; }

    public required IReadOnlyList<ApprovalTaskProgressDto> Tasks { get; init; }
}

/// <summary>挂起原因：资源键 <c>ui.kernel.approval.reason.{Key}</c> 与占位符参数。</summary>
public sealed record ApprovalSuspendReasonDto(string Key, IReadOnlyDictionary<string, string> Args);

/// <summary>审批进度。</summary>
public sealed record ApprovalInstanceDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    public required Guid InitiatorId { get; init; }

    public Guid? DepartmentId { get; init; }

    public required string Status { get; init; }

    public required int CurrentNode { get; init; }

    public ApprovalSuspendReasonDto? SuspendReason { get; init; }

    public required DateTimeOffset SubmittedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public required IReadOnlyList<ApprovalNodeProgressDto> Nodes { get; init; }
}
