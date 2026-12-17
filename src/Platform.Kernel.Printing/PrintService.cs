using System.Globalization;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Options;
using Platform.Kernel.Jobs;
using Platform.Kernel.Printing.Domain;
using Platform.Kernel.Web;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Printing;

/// <summary>一份渲染好的 PDF。</summary>
internal sealed record PrintDocument(string FileName, byte[] Content, int RecordCount);

/// <summary>
/// 打印用例（F-K08，BE-302）：按模板把一批记录渲染成一个 PDF（同步，记录数有上限），或提交后台任务（任务中心，记录数上限更高）；
/// 设计器预览。记录由数据源按数据范围读取，范围外或不存在的 ID 整体按 404 处理，不印出部分结果。Scoped。
/// </summary>
internal sealed class PrintService(
    PrintTemplateService templates,
    PrintAccess access,
    IEnumerable<IPrintDataSource> dataSources,
    PrintPdfRenderer renderer,
    IJobCenter jobs,
    LocaleResources texts,
    IOptions<PrintOptions> options,
    TimeProvider timeProvider)
{
    private PrintOptions Options => options.Value;

    /// <summary>同步打印；超过 <see cref="PrintOptions.SyncMaxRecords"/> 条返回 422，提示改用后台任务。</summary>
    public Task<Result<PrintDocument>> RenderAsync(RenderPrintRequest request, CancellationToken cancellationToken) =>
        RenderCoreAsync(request, Options.SyncMaxRecords, cancellationToken);

    /// <summary>后台任务里的打印：上限为 <see cref="PrintOptions.AsyncMaxRecords"/>。</summary>
    public Task<Result<PrintDocument>> RenderForJobAsync(RenderPrintRequest request, CancellationToken cancellationToken) =>
        RenderCoreAsync(request, Options.AsyncMaxRecords, cancellationToken);

    /// <summary>提交后台打印任务：先同步校验（权限、模板、记录数），通过才入队。记录是否存在在任务执行时读取。</summary>
    public async Task<Result<PrintJobDto>> EnqueueAsync(RenderPrintRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var checkedRequest = await CheckAsync(request, Options.AsyncMaxRecords, cancellationToken).ConfigureAwait(false);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var taskId = await jobs.EnqueueAsync(
            new JobRequest
            {
                Type = PrintJobHandler.JobType,
                TitleKey = "ui.kernel.print.job.title",
                TitleArgs = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["object"] = Title(request.ObjectCode!),
                    ["count"] = request.Ids!.Count.ToString(CultureInfo.InvariantCulture),
                },
                ObjectCode = request.ObjectCode,
                Payload = new RenderPrintRequest { ObjectCode = request.ObjectCode, TemplateId = checkedRequest.Value.Template.Id, Ids = request.Ids },
            },
            cancellationToken).ConfigureAwait(false);
        return new PrintJobDto { TaskId = taskId };
    }

    /// <summary>预览未保存的版面（设计器用）。</summary>
    public async Task<Result<PrintDocument>> PreviewAsync(string objectCode, PreviewPrintRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var allowed = await access.AuthorizeAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        if (request.Layout is null)
        {
            return AppError.Validation(FieldError.Validation("layout", "validation.required"));
        }

        if (PrintLayoutValidator.Validate(request.Layout, allowed.Value) is { Count: > 0 } errors)
        {
            return AppError.Validation(errors);
        }

        PrintRecord record;
        if (request.RecordId is { } recordId)
        {
            var loaded = await LoadRecordsAsync(allowed.Value, [recordId], cancellationToken).ConfigureAwait(false);
            if (loaded.IsFailure)
            {
                return loaded.Error;
            }

            record = loaded.Value[0];
        }
        else
        {
            record = SampleData.Build(request.Layout, allowed.Value);
        }

        return await RenderPdfAsync(request.Layout, [record], objectCode, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<PrintDocument>> RenderCoreAsync(RenderPrintRequest request, int maxRecords, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var checkedRequest = await CheckAsync(request, maxRecords, cancellationToken).ConfigureAwait(false);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var (printObject, template) = checkedRequest.Value;
        var loaded = await LoadRecordsAsync(printObject, request.Ids!, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        return await RenderPdfAsync(template.Layout, loaded.Value, printObject.ObjectCode, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>请求校验：登录与权限、记录数、模板存在。</summary>
    private async Task<Result<(PrintObjectDefinition Object, PrintTemplate Template)>> CheckAsync(RenderPrintRequest request, int maxRecords, CancellationToken cancellationToken)
    {
        var allowed = await access.AuthorizeAsync(request.ObjectCode, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        if (request.Ids is not { Count: > 0 })
        {
            return AppError.Validation(FieldError.Validation("ids", "validation.required"));
        }

        if (request.Ids.Distinct().Count() != request.Ids.Count)
        {
            return AppError.Validation(FieldError.Validation("ids", "validation.duplicated"));
        }

        if (request.Ids.Count > maxRecords)
        {
            return new AppError(PrintErrors.TooManyRecords, new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxRecords });
        }

        var all = await templates.LoadAsync(allowed.Value.ObjectCode, cancellationToken).ConfigureAwait(false);
        var template = request.TemplateId is { } templateId
            ? all.FirstOrDefault(item => item.Id == templateId)
            : all.FirstOrDefault(item => item.IsDefault) ?? (all.Count > 0 ? all[0] : null);
        if (template is null)
        {
            // 指定的模板不存在按 404；没指定而对象一套模板都没有，是业务上要先去设计
            return request.TemplateId is null ? PrintErrors.NoTemplate : AppError.NotFound();
        }

        return (allowed.Value, template);
    }

    /// <summary>读记录并按请求顺序排列；任何一条读不到（不存在、其他租户、数据范围外）整体 404。</summary>
    private async Task<Result<IReadOnlyList<PrintRecord>>> LoadRecordsAsync(PrintObjectDefinition printObject, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var source = dataSources.FirstOrDefault(item => string.Equals(item.ObjectCode, printObject.ObjectCode, StringComparison.Ordinal));
        if (source is null)
        {
            return PrintErrors.ObjectNotPrintable;
        }

        var loaded = (await source.LoadAsync(ids, cancellationToken).ConfigureAwait(false)).ToDictionary(item => item.Id);
        var ordered = new List<PrintRecord>(ids.Count);
        foreach (var id in ids)
        {
            if (!loaded.TryGetValue(id, out var record))
            {
                return AppError.NotFound();
            }

            ordered.Add(record);
        }

        return ordered;
    }

    private async Task<Result<PrintDocument>> RenderPdfAsync(PrintLayout layout, IReadOnlyList<PrintRecord> records, string objectCode, CancellationToken cancellationToken)
    {
        byte[] pdf;
        try
        {
            // 渲染是纯 CPU 计算，放到线程池，不占住请求线程
            pdf = await Task.Run(() => renderer.Render(layout, records), cancellationToken).ConfigureAwait(false);
        }
        catch (PrintRenderException exception)
        {
            return new AppError(
                PrintErrors.BarcodeInvalid,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["index"] = exception.RecordIndex + 1 },
                detail: exception.Message);
        }

        return new PrintDocument(FileName(objectCode, timeProvider.GetUtcNow()), pdf, records.Count);
    }

    /// <summary>业务对象的显示名：资源键 <c>ui.{对象代码}.title</c>（docs/standards/05 §2），没有时退回对象代码。</summary>
    private string Title(string objectCode) => texts.Find($"ui.{objectCode}.title") ?? objectCode;

    /// <summary>下载文件名：<c>{显示名}_{yyyyMMddHHmmss}.pdf</c>。</summary>
    private string FileName(string objectCode, DateTimeOffset now)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['"', '<', '>', '|', ':', '*', '?', '\\', '/']).ToHashSet();
        var safe = new string([.. Title(objectCode).Select(character => invalid.Contains(character) ? '_' : character)]);
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Options.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
        return $"{safe}_{TimeZoneInfo.ConvertTime(now, zone).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.pdf";
    }
}

/// <summary>设计器预览用的示例数据：版面里用到的每个字段值是 <c>[字段键]</c>（ASCII，一维码也能编码），明细表给三行。</summary>
internal static class SampleData
{
    public const int DetailRows = 3;

    public static PrintRecord Build(PrintLayout layout, PrintObjectDefinition printObject)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal);
        foreach (var element in layout.Elements)
        {
            switch (element.Type)
            {
                case PrintElementTypes.Text or PrintElementTypes.Barcode:
                    foreach (var key in PrintText.Keys(element.Text ?? ""))
                    {
                        values[key] = $"[{key}]";
                    }

                    break;
                case PrintElementTypes.Field when element.FieldKey is { } fieldKey:
                    values[fieldKey] = $"[{fieldKey}]";
                    break;
                case PrintElementTypes.Table when element.DetailKey is { } detailKey && printObject.Details.Any(detail => detail.Key == detailKey):
                    var sampleRow = new Dictionary<string, string?>(StringComparer.Ordinal);
                    foreach (var column in element.Columns ?? [])
                    {
                        sampleRow[column.FieldKey] = $"[{column.FieldKey}]";
                    }

                    details[detailKey] = [.. Enumerable.Range(1, DetailRows).Select(_ => (IReadOnlyDictionary<string, string?>)sampleRow)];
                    break;
            }
        }

        return new PrintRecord(Guid.Empty, values) { Details = details };
    }
}
