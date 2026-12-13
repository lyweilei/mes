using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Approval.Domain;

/// <summary>审批实例状态的存储值。</summary>
internal static class ApprovalStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Withdrawn = "withdrawn";

    /// <summary>异常挂起后由管理员打回发起人，等待重新提交。</summary>
    public const string Returned = "returned";

    /// <summary>找不到审批人，异常挂起（BE-207 处理）。</summary>
    public const string Suspended = "suspended";
}

/// <summary>一次提交审批形成的实例，表 <c>kernel.approval_instance</c>。节点配置在提交时快照，之后修改流程不影响进行中的实例。</summary>
[Audited("kernel.approval", LabelProperty = "RecordLabel")]
internal sealed class ApprovalInstance : ITenantOwned, IVersioned
{
    private ApprovalInstance()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    public Guid RecordId { get; private set; }

    public string? RecordLabel { get; private set; }

    public Guid InitiatorId { get; private set; }

    /// <summary>发起部门（流程用到部门时）。</summary>
    public Guid? DepartmentId { get; private set; }

    public string Status { get; private set; } = ApprovalStatus.Pending;

    /// <summary>当前节点序号（从 0 起）。</summary>
    public int CurrentNode { get; private set; }

    /// <summary>节点配置快照（jsonb）。</summary>
    public string Nodes { get; private set; } = "[]";

    /// <summary>挂起原因的资源键后缀（<c>ui.kernel.approval.reason.{key}</c>）；未挂起为空。</summary>
    public string? SuspendReason { get; private set; }

    /// <summary>挂起原因的文案参数（jsonb，字符串字典）。</summary>
    public string? SuspendArgs { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public uint Version { get; private set; }

    public bool IsActive => Status is ApprovalStatus.Pending or ApprovalStatus.Suspended;

    public static ApprovalInstance Create(
        string objectCode, Guid recordId, string? recordLabel, Guid initiatorId, Guid? departmentId, string nodesJson, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(),
            ObjectCode = objectCode,
            RecordId = recordId,
            RecordLabel = recordLabel,
            InitiatorId = initiatorId,
            DepartmentId = departmentId,
            Nodes = nodesJson,
            SubmittedAt = now,
        };

    public void MoveTo(int nodeIndex)
    {
        CurrentNode = nodeIndex;
        Status = ApprovalStatus.Pending;
        SuspendReason = null;
        SuspendArgs = null;
    }

    public void Suspend(int nodeIndex, string reasonKey, string? argsJson)
    {
        CurrentNode = nodeIndex;
        Status = ApprovalStatus.Suspended;
        SuspendReason = reasonKey;
        SuspendArgs = argsJson;
    }

    public void Approve(DateTimeOffset now) => Finish(ApprovalStatus.Approved, now);

    public void Reject(DateTimeOffset now) => Finish(ApprovalStatus.Rejected, now);

    public void Return(DateTimeOffset now) => Finish(ApprovalStatus.Returned, now);

    public void Withdraw(DateTimeOffset now) => Finish(ApprovalStatus.Withdrawn, now);

    private void Finish(string status, DateTimeOffset now)
    {
        Status = status;
        FinishedAt = now;
        SuspendReason = null;
        SuspendArgs = null;
    }
}
