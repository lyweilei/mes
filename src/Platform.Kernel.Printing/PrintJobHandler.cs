using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Jobs;

namespace Platform.Kernel.Printing;

/// <summary>
/// 后台打印任务（批量打印超过同步上限时走任务中心）：渲染一个 PDF 作为任务结果，用户在任务中心下载。以提交人身份运行，权限与数据范围同同步打印。
/// 打印用例依赖任务中心（<see cref="IJobCenter"/>），而任务中心依赖全部处理器：处理器不能在构造时依赖打印用例，否则解析时循环依赖，所以在执行时才解析。
/// </summary>
internal sealed class PrintJobHandler(IServiceProvider services) : IJobHandler
{
    public const string JobType = "kernel.print";

    public string Type => JobType;

    public async Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var print = services.GetRequiredService<PrintService>();
        var request = context.GetPayload<RenderPrintRequest>();
        await context.ReportProgressAsync(0, request.Ids?.Count ?? 0, cancellationToken).ConfigureAwait(false);

        var rendered = await print.RenderForJobAsync(request, cancellationToken).ConfigureAwait(false);
        if (rendered.IsFailure)
        {
            // 失败原因显示为错误码文案（前端资源 error.<code>）；参数随任务一并保存
            throw new JobFailedException($"error.{rendered.Error.Code.Code}")
            {
                Args = rendered.Error.Args.ToDictionary(pair => pair.Key, pair => Convert.ToString(pair.Value, System.Globalization.CultureInfo.InvariantCulture) ?? "", StringComparer.Ordinal),
            };
        }

        using var content = new MemoryStream(rendered.Value.Content);
        await context.SaveResultFileAsync(rendered.Value.FileName, "application/pdf", content, cancellationToken).ConfigureAwait(false);
        await context.ReportProgressAsync(rendered.Value.RecordCount, rendered.Value.RecordCount, cancellationToken).ConfigureAwait(false);
        context.SetResult($"{{\"records\":{rendered.Value.RecordCount}}}");
    }
}
