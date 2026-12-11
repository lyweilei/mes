using BuildingBlocks.Auditing;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.AuditLog.Domain;

/// <summary>
/// 一条操作日志，表 <c>kernel.audit_log</c>。只追加（<see cref="IAppendOnly"/>）：建表时由数据层加触发器，数据库拒绝修改与删除；永久保留。
/// 写入走 <c>AuditWriter</c>（同业务事务的原生 SQL），这里的实体只用来建表与查询，没有任何修改方法。
/// </summary>
internal sealed class AuditLogEntry : ITenantOwned, IAppendOnly
{
    private AuditLogEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>操作人（基础资料用户 ID）；系统动作为空。</summary>
    public Guid? UserId { get; private set; }

    public string Category { get; private set; } = "";

    public string Action { get; private set; } = "";

    public string? ObjectCode { get; private set; }

    public Guid? RecordId { get; private set; }

    public string? RecordLabel { get; private set; }

    /// <summary>字段变更（jsonb 数组：<c>[{field, old, new}]</c>）。</summary>
    public string Changes { get; private set; } = "[]";

    public string? Detail { get; private set; }
}
