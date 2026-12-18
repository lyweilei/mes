namespace Platform.TenantManagement.Usage;

/// <summary>
/// 租户按日用量（<c>platform.tenant_usage_daily</c>，平台层，BE-405、PRD F-O03）：每个租户每个自然日（北京时间）一行，
/// 记录当日发出的短信条数与采集时刻的附件存储量。只统计、不限制。
/// </summary>
internal sealed class TenantUsageDaily
{
    public Guid TenantId { get; set; }

    /// <summary>用量所属日期（北京时间的自然日）。</summary>
    public DateOnly UsageDate { get; set; }

    /// <summary>当日实际发出的短信条数（登录验证码与换绑验证码；被拒绝或发送失败的不计）。</summary>
    public int SmsCount { get; set; }

    /// <summary>当日末（当日尚未结束时为采集时刻）已就绪附件的总字节数。</summary>
    public long StorageBytes { get; set; }

    /// <summary>当日末（同上）已就绪附件的个数。</summary>
    public int AttachmentCount { get; set; }

    public DateTimeOffset CollectedAt { get; set; }
}
