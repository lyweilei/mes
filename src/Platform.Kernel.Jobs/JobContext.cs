using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Attachments;
using Platform.Kernel.Jobs.Persistence;

namespace Platform.Kernel.Jobs;

/// <summary>处理器的执行上下文：进度节流写库并顺带检查取消，结果文件写入对象存储。每次执行一个实例，不跨线程使用。</summary>
internal sealed class JobContext(
    Guid taskId,
    Guid tenantId,
    string payloadJson,
    JobDbContext db,
    IObjectStorage storage,
    TimeProvider timeProvider,
    TimeSpan progressInterval) : IJobContext
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private DateTimeOffset _lastWrite = DateTimeOffset.MinValue;

    public Guid TaskId => taskId;

    public string PayloadJson => payloadJson;

    public long Processed { get; private set; }

    public long Total { get; private set; }

    public string? ResultJson { get; private set; }

    public ResultFileInfo? ResultFile { get; private set; }

    public T GetPayload<T>() =>
        JsonSerializer.Deserialize<T>(payloadJson, _json) ?? throw new InvalidOperationException($"任务 {taskId} 的参数为空，无法反序列化为 {typeof(T).Name}。");

    public async Task ReportProgressAsync(long processed, long total, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(processed);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        Processed = processed;
        Total = total;

        var now = timeProvider.GetUtcNow();
        if (now - _lastWrite < progressInterval)
        {
            return;
        }

        _lastWrite = now;
        var cancelRequested = await db.ExecuteInTransactionAsync(
            async token =>
            {
                await db.Tasks.Where(item => item.Id == taskId)
                    .ExecuteUpdateAsync(set => set.SetProperty(item => item.Processed, processed).SetProperty(item => item.Total, total), token).ConfigureAwait(false);
                return await db.Tasks.AsNoTracking().AnyAsync(item => item.Id == taskId && item.CancelRequested, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        if (cancelRequested)
        {
            throw new JobCancelledException();
        }
    }

    public void SetResult(string resultJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resultJson);
        using var _ = JsonDocument.Parse(resultJson);
        ResultJson = resultJson;
    }

    public async Task SaveResultFileAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(content);

        // 对象键带租户与任务 ID；显示用文件名只存数据库，不进键（避免特殊字符）
        var key = ResultKey(tenantId, taskId);
        await storage.PutAsync(key, content, contentType, cancellationToken).ConfigureAwait(false);
        var size = await storage.GetSizeAsync(key, cancellationToken).ConfigureAwait(false) ?? 0;
        ResultFile = new ResultFileInfo(key, fileName, contentType, size);
    }

    /// <summary>结果文件的对象键。</summary>
    public static string ResultKey(Guid tenantId, Guid taskId) => $"jobs/{tenantId:N}/{taskId:N}/result";
}

/// <summary>处理器保存的结果文件。</summary>
internal sealed record ResultFileInfo(string Key, string FileName, string ContentType, long Size);

/// <summary>用户取消了任务：由进度上报抛出，执行器据此把任务标记为已取消。</summary>
internal sealed class JobCancelledException : OperationCanceledException
{
    public JobCancelledException()
        : base("任务已被用户取消。")
    {
    }
}
