namespace Platform.Kernel.Jobs;

/// <summary>任务中心里的一条任务。</summary>
public sealed record JobTaskDto
{
    public required Guid Id { get; init; }

    public required string Type { get; init; }

    public required string TitleKey { get; init; }

    public required IReadOnlyDictionary<string, string> TitleArgs { get; init; }

    public string? ObjectCode { get; init; }

    /// <summary><c>pending</c> / <c>running</c> / <c>succeeded</c> / <c>failed</c> / <c>cancelled</c>。</summary>
    public required string Status { get; init; }

    /// <summary>已处理量。</summary>
    public required long Processed { get; init; }

    /// <summary>总量；0 表示未知，前端显示不确定进度。</summary>
    public required long Total { get; init; }

    /// <summary>已请求取消，等待处理器响应。</summary>
    public required bool CancelRequested { get; init; }

    /// <summary>结果摘要（JSON 文本，由处理器定义）。</summary>
    public string? Result { get; init; }

    public bool HasResultFile { get; init; }

    public string? ResultFileName { get; init; }

    public long? ResultFileSize { get; init; }

    /// <summary>失败原因资源键。</summary>
    public string? ErrorKey { get; init; }

    public IReadOnlyDictionary<string, string>? ErrorArgs { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>保留截止时间，之后任务与结果文件被清除。</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
}

/// <summary>结果文件的短时效下载地址。</summary>
public sealed record JobDownloadDto
{
    public required string Url { get; init; }

    public required string FileName { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
