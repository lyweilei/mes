using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Approval.Domain;

/// <summary>租户对某业务对象配置的审批流，表 <c>kernel.approval_flow</c>；每个租户每个对象一条固定流程（本期不支持条件分支）。</summary>
[Audited("kernel.approval_flow", Category = "config", LabelProperty = "ObjectCode")]
internal sealed class ApprovalFlow : ITenantOwned, IVersioned
{
    private ApprovalFlow()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    public bool IsEnabled { get; private set; }

    /// <summary>节点（jsonb，<c>ApprovalNodeDto</c> 数组）。</summary>
    public string Nodes { get; private set; } = "[]";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static ApprovalFlow Create(string objectCode, bool isEnabled, string nodesJson, DateTimeOffset now, Guid? userId) => new()
    {
        Id = Guid.CreateVersion7(),
        ObjectCode = objectCode,
        IsEnabled = isEnabled,
        Nodes = nodesJson,
        CreatedAt = now,
        UpdatedAt = now,
        UpdatedBy = userId,
    };

    public void Update(bool isEnabled, string nodesJson, DateTimeOffset now, Guid? userId)
    {
        IsEnabled = isEnabled;
        Nodes = nodesJson;
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}
