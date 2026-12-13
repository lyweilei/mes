using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Approval.Domain;

/// <summary>待办状态的存储值。</summary>
internal static class ApprovalTaskStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    /// <summary>已转交给他人（转交产生新的待办）。</summary>
    public const string Transferred = "transferred";

    /// <summary>或签中他人已同意、驳回或流程被撤回，本待办作废。</summary>
    public const string Canceled = "canceled";
}

/// <summary>一个审批人在一个节点上的待办，表 <c>kernel.approval_task</c>。</summary>
internal sealed class ApprovalTask : ITenantOwned, IVersioned
{
    private ApprovalTask()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public uint Version { get; private set; }

    public Guid InstanceId { get; private set; }

    public int NodeIndex { get; private set; }

    public Guid AssigneeId { get; private set; }

    public string Status { get; private set; } = ApprovalTaskStatus.Pending;

    public string? Comment { get; private set; }

    /// <summary>转交而来时，原待办 ID。</summary>
    public Guid? TransferredFromTaskId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ActedAt { get; private set; }

    public static ApprovalTask Create(Guid instanceId, int nodeIndex, Guid assigneeId, DateTimeOffset now, Guid? transferredFrom = null) => new()
    {
        Id = Guid.CreateVersion7(),
        InstanceId = instanceId,
        NodeIndex = nodeIndex,
        AssigneeId = assigneeId,
        TransferredFromTaskId = transferredFrom,
        CreatedAt = now,
    };

    public void Act(string status, string? comment, DateTimeOffset now)
    {
        Status = status;
        Comment = comment;
        ActedAt = now;
    }
}
