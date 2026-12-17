using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Kernel.Jobs;

/// <summary>任务（任务中心，F-K09）的状态。字符串值即数据库与接口取值。</summary>
public static class JobStatuses
{
    public const string Pending = "pending";

    public const string Running = "running";

    public const string Succeeded = "succeeded";

    public const string Failed = "failed";

    public const string Cancelled = "cancelled";

    /// <summary>不会再变化的状态。</summary>
    public static bool IsFinal(string status) => status is Succeeded or Failed or Cancelled;
}

/// <summary>提交一个后台任务。任务属于当前租户与当前用户（取自 <c>ITenantContext</c>），作业参数里带租户并在执行时重建上下文（T7）。</summary>
public sealed record JobRequest
{
    /// <summary>任务类型，对应 <see cref="IJobHandler.Type"/>，以模块代码开头，如 <c>kernel.export</c>。</summary>
    public required string Type { get; init; }

    /// <summary>任务标题资源键（任务中心列表显示，规范 05）。</summary>
    public required string TitleKey { get; init; }

    /// <summary>标题占位符参数。</summary>
    public IReadOnlyDictionary<string, string>? TitleArgs { get; init; }

    /// <summary>业务对象代码，供任务中心按对象归类；可为空。</summary>
    public string? ObjectCode { get; init; }

    /// <summary>传给处理器的参数，序列化为 JSON 保存；不要放大块数据（大文件先存附件 / 对象存储，只传引用）。</summary>
    public object? Payload { get; init; }
}

/// <summary>任务中心：模块通过它提交长任务（导入、导出、批量下发…），统一显示进度与结果。Scoped。</summary>
public interface IJobCenter
{
    /// <summary>提交任务并返回任务 ID。任务先写入任务中心（待执行），再交给后台执行器；需要租户上下文。</summary>
    Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken);
}

/// <summary>任务处理器。模块实现并通过 <see cref="JobServiceCollectionExtensions.AddJobHandler{THandler}"/> 注册；每次执行解析一个新的实例（Scoped，租户上下文已建立）。</summary>
public interface IJobHandler
{
    /// <summary>处理的任务类型，全系统唯一。</summary>
    string Type { get; }

    /// <summary>执行任务。正常返回即成功；抛出 <see cref="JobFailedException"/> 表示业务失败（文案可显示给用户），其他异常记日志并显示通用失败文案。</summary>
    Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken);
}

/// <summary>处理器拿到的执行上下文。</summary>
public interface IJobContext
{
    /// <summary>任务 ID。</summary>
    Guid TaskId { get; }

    /// <summary>提交时的参数（JSON）。</summary>
    string PayloadJson { get; }

    /// <summary>反序列化提交时的参数。</summary>
    T GetPayload<T>();

    /// <summary>
    /// 上报进度。<paramref name="total"/> 未知时传 0。写库有节流（间隔很短的连续上报只保留最新值），写库时顺带检查任务是否被取消（所以取消有至多一个节流间隔的延迟）：
    /// 被取消时抛出 <see cref="OperationCanceledException"/>，处理器不要吞掉它。
    /// </summary>
    Task ReportProgressAsync(long processed, long total, CancellationToken cancellationToken);

    /// <summary>设置结果摘要（JSON，如导入的成功 / 失败行数）；任务中心原样返回给前端。</summary>
    void SetResult(string resultJson);

    /// <summary>把结果文件存入对象存储并挂到任务上，用户在任务中心下载；一个任务只有一个结果文件，重复调用覆盖前一个。</summary>
    Task SaveResultFileAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken);
}

/// <summary>处理器报告的业务失败：<see cref="MessageKey"/> 是资源键（规范 05），任务中心据此显示失败原因。</summary>
public sealed class JobFailedException : Exception
{
    public JobFailedException()
        : this("ui.kernel.job.error.unexpected")
    {
    }

    public JobFailedException(string messageKey)
        : base(messageKey) => MessageKey = messageKey;

    public JobFailedException(string messageKey, Exception innerException)
        : base(messageKey, innerException) => MessageKey = messageKey;

    /// <summary>失败原因的资源键。</summary>
    public string MessageKey { get; }

    /// <summary>文案占位符参数。</summary>
    public IReadOnlyDictionary<string, string> Args { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>任务中心的错误码（docs/standards/04 §5 kernel）。</summary>
public static class JobErrors
{
    /// <summary>任务已结束（成功、失败或已取消），不能再取消。</summary>
    public static readonly ErrorCode AlreadyFinished = new("kernel.job.already_finished", ErrorKind.BusinessRule);

    /// <summary>任务还没有结束，不能删除；请先取消。</summary>
    public static readonly ErrorCode NotFinished = new("kernel.job.not_finished", ErrorKind.BusinessRule);

    /// <summary>任务没有结果文件，或结果文件已过保留期。</summary>
    public static readonly ErrorCode NoResultFile = new("kernel.job.no_result_file", ErrorKind.NotFound);
}

/// <summary>注册任务处理器。</summary>
public static class JobServiceCollectionExtensions
{
    /// <summary>注册一个任务处理器（Scoped）。在 <c>IAppModule.RegisterServices</c> 中调用。</summary>
    public static IServiceCollection AddJobHandler<THandler>(this IServiceCollection services)
        where THandler : class, IJobHandler
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IJobHandler, THandler>());
        return services;
    }
}
