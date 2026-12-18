namespace Platform.TenantManagement.Usage;

/// <summary>一天的用量。</summary>
/// <param name="Date">日期（北京时间自然日）。</param>
/// <param name="SmsCount">当日短信条数。</param>
/// <param name="StorageBytes">当日末附件存储字节数。</param>
/// <param name="AttachmentCount">当日末附件个数。</param>
public sealed record TenantUsageDayDto(DateOnly Date, int SmsCount, long StorageBytes, int AttachmentCount);

/// <summary>某租户一段时间的用量趋势。</summary>
/// <param name="TenantId">租户 ID。</param>
/// <param name="From">起始日期（含）。</param>
/// <param name="To">结束日期（含）。</param>
/// <param name="SmsTotal">区间内短信总条数。</param>
/// <param name="Days">按日期升序；没有采集到的日期不出现。</param>
public sealed record TenantUsageDto(Guid TenantId, DateOnly From, DateOnly To, int SmsTotal, IReadOnlyList<TenantUsageDayDto> Days);

/// <summary>租户用量概览的一行。</summary>
/// <param name="TenantId">租户 ID。</param>
/// <param name="TenantName">企业名称。</param>
/// <param name="SmsCount">所选月份的短信总条数。</param>
/// <param name="StorageBytes">所选月份最后一次采集的附件存储字节数。</param>
/// <param name="AttachmentCount">同上的附件个数。</param>
public sealed record TenantUsageOverviewItemDto(Guid TenantId, string TenantName, int SmsCount, long StorageBytes, int AttachmentCount);

/// <summary>一次采集的结果。</summary>
/// <param name="Rows">写入或更新的租户日用量行数。</param>
public sealed record TenantUsageCollectResult(int Rows);
