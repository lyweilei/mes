namespace Platform.Kernel.Jobs;

/// <summary>任务中心配置（配置节 <c>Jobs</c>）。</summary>
public sealed class JobOptions
{
    public const string SectionName = "Jobs";

    /// <summary>执行方式：<c>Hangfire</c>（默认，持久化队列，重启不丢）或 <c>Inline</c>（进程内直接执行，不持久化；只用于测试与生成 OpenAPI 文档的宿主）。</summary>
    public string Mode { get; set; } = ModeHangfire;

    /// <summary>Hangfire 并发工作线程数。</summary>
    public int WorkerCount { get; set; } = 4;

    /// <summary>任务结束后在任务中心保留的天数（PRD F-K09：7 天）。过期的任务记录与结果文件被清除。</summary>
    public int RetentionDays { get; set; } = 7;

    /// <summary>进度写库的最小间隔（毫秒）；间隔内的上报只保留在内存里。</summary>
    public int ProgressIntervalMilliseconds { get; set; } = 500;

    public const string ModeHangfire = "Hangfire";

    public const string ModeInline = "Inline";

    internal TimeSpan Retention => TimeSpan.FromDays(Math.Max(RetentionDays, 1));
}
