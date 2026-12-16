using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Jobs.Domain;

/// <summary>任务中心里的一条任务，表 <c>kernel.job_task</c>。属于提交它的用户；执行期的进度与取消标记用单条 UPDATE 写入，避免与用户操作互相覆盖。</summary>
internal sealed class JobTask : ITenantOwned
{
    private JobTask()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>提交人。</summary>
    public Guid UserId { get; private set; }

    public string Type { get; private set; } = "";

    public string TitleKey { get; private set; } = "";

    /// <summary>标题参数（jsonb，字符串字典）。</summary>
    public string TitleArgs { get; private set; } = "{}";

    public string? ObjectCode { get; private set; }

    /// <summary>处理器参数（jsonb）。</summary>
    public string Payload { get; private set; } = "null";

    public string Status { get; private set; } = JobStatuses.Pending;

    public long Processed { get; private set; }

    /// <summary>总量；未知为 0。</summary>
    public long Total { get; private set; }

    /// <summary>用户请求取消（执行中的任务由处理器在下一次上报进度时发现）。</summary>
    public bool CancelRequested { get; private set; }

    /// <summary>结果摘要（jsonb）。</summary>
    public string? Result { get; private set; }

    public string? ResultKey { get; private set; }

    public string? ResultFileName { get; private set; }

    public string? ResultContentType { get; private set; }

    public long? ResultSize { get; private set; }

    public string? ErrorKey { get; private set; }

    /// <summary>失败文案参数（jsonb）。</summary>
    public string? ErrorArgs { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>保留截止时间：结束后保留 <c>Jobs:RetentionDays</c> 天，过期的任务与结果文件被清除；未结束时为空。</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public static JobTask Create(Guid userId, string type, string titleKey, string titleArgsJson, string? objectCode, string payloadJson, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        Type = type,
        TitleKey = titleKey,
        TitleArgs = titleArgsJson,
        ObjectCode = objectCode,
        Payload = payloadJson,
        CreatedAt = now,
    };
}
