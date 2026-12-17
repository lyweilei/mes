using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.Auditing;
using Platform.Kernel.Jobs;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>
/// 后台导入任务：以提交人身份运行，权限、字段权限与同步的新建一致。结果摘要见 <see cref="ImportResultDto"/>，有失败行时结果文件是错误回执。
/// 导入用例依赖任务中心（<see cref="IJobCenter"/>），而任务中心依赖全部处理器：处理器不能在构造时依赖它们，所以在执行时才解析（同打印任务）。
/// </summary>
internal sealed class ImportJobHandler(IServiceProvider services) : IJobHandler
{
    public const string JobType = "kernel.import";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public string Type => JobType;

    public async Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var payload = context.GetPayload<ImportJobPayload>();
        var storage = services.GetRequiredService<IObjectStorage>();
        try
        {
            await RunAsync(context, payload, storage, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // 成功、失败或用户取消后源文件都不再需要；但宿主关闭打断时任务会在重启后重新投递，源文件要留着
            if (!cancellationToken.IsCancellationRequested)
            {
                await storage.DeleteAsync(payload.SourceKey, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task RunAsync(IJobContext context, ImportJobPayload payload, IObjectStorage storage, CancellationToken cancellationToken)
    {
        var service = services.GetRequiredService<ImportService>();
        var options = services.GetRequiredService<IOptions<ImportExportOptions>>().Value;
        var texts = services.GetRequiredService<LocaleResources>();
        var timeProvider = services.GetRequiredService<TimeProvider>();

        var planned = await service.BuildPlanAsync(payload.ObjectCode, cancellationToken).ConfigureAwait(false);
        if (planned.IsFailure)
        {
            throw new JobFailedException($"error.{planned.Error.Code.Code}");
        }

        byte[] file;
        try
        {
            await using var stream = await storage.OpenReadAsync(payload.SourceKey, cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            file = buffer.ToArray();
        }
        catch (FileNotFoundException exception)
        {
            throw new JobFailedException("ui.kernel.import.error.source_missing", exception);
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);
        var runner = new ImportRunner(
            services.GetServices<Importing.IImportHandler>(),
            new ImportMessages(texts),
            new ImportCellParser(texts, zone),
            services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ImportRunner>>());

        var outcome = await runner.RunAsync(planned.Value, file, payload.Mode, payload.DryRun, options.ImportMaxRows, context, cancellationToken).ConfigureAwait(false);

        if (outcome.Receipt is { } receipt)
        {
            var name = $"{Export.ExportFileNames.Safe($"{planned.Value.Title}_{texts.Text("ui.kernel.import.receipt.file_suffix")}")}_{ImportService.Timestamp(timeProvider.GetUtcNow(), zone)}.xlsx";
            using var content = new MemoryStream(receipt, writable: false);
            await context.SaveResultFileAsync(name, Export.ListExcelWriter.ContentType, content, cancellationToken).ConfigureAwait(false);
        }

        context.SetResult(JsonSerializer.Serialize(
            new ImportResultDto
            {
                ObjectCode = payload.ObjectCode,
                Mode = payload.Mode,
                DryRun = payload.DryRun,
                Total = outcome.Total,
                Succeeded = outcome.Succeeded,
                Failed = outcome.Failed,
                Committed = outcome.Committed,
            },
            _json));

        // 正式导入记入操作日志（F-K10）；试导入不改数据，不记
        if (!payload.DryRun && services.GetService<IAuditLog>() is { } audit)
        {
            await audit.WriteAsync(
                new AuditEntry
                {
                    Category = AuditCategories.ImportExport,
                    Action = AuditActions.Import,
                    ObjectCode = payload.ObjectCode,
                    Detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"mode={payload.Mode}; total={outcome.Total}; succeeded={outcome.Succeeded}; failed={outcome.Failed}; committed={outcome.Committed}; file={payload.FileName}"),
                },
                cancellationToken).ConfigureAwait(false);
        }
    }
}
