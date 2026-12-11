using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Numbering.Domain;

/// <summary>租户对某业务对象配置的编码规则，表 <c>kernel.numbering_rule</c>；每个租户每个对象至多一条。</summary>
[Audited("kernel.numbering_rule", Category = "config", LabelProperty = "ObjectCode")]
internal sealed class NumberingRule : ITenantOwned, IVersioned
{
    private NumberingRule()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    /// <summary>存储值：<c>auto</c> / <c>manual</c> / <c>auto_editable</c>。</summary>
    public string Mode { get; private set; } = "manual";

    /// <summary>编码段（jsonb，<c>SegmentDto</c> 数组）。</summary>
    public string Segments { get; private set; } = "[]";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static NumberingRule Create(string objectCode, string mode, string segmentsJson, DateTimeOffset now, Guid? userId) => new()
    {
        Id = Guid.CreateVersion7(),
        ObjectCode = objectCode,
        Mode = mode,
        Segments = segmentsJson,
        CreatedAt = now,
        UpdatedAt = now,
        UpdatedBy = userId,
    };

    public void Update(string mode, string segmentsJson, DateTimeOffset now, Guid? userId)
    {
        Mode = mode;
        Segments = segmentsJson;
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}

/// <summary>流水计数，表 <c>kernel.numbering_counter</c>。只经原子 upsert 递增，不经 EF 实体读写；实体仅用于建表。</summary>
internal sealed class NumberingCounter : ITenantOwned
{
    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    /// <summary>计数范围键，见 <c>NumberFormat.ScopeKey</c>。</summary>
    public string ScopeKey { get; private set; } = "";

    /// <summary>已分配的最大流水值。</summary>
    public long CurrentValue { get; private set; }
}
