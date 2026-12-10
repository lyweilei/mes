using System.Globalization;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Export;

/// <summary>同步导出生成的 xlsx 文件（MIME 类型见 <see cref="ListExcelWriter.ContentType"/>）。</summary>
/// <param name="FileName">下载文件名（含 <c>.xlsx</c>，可含中文，由响应头以 UTF-8 编码给出）。</param>
/// <param name="Content">文件内容。</param>
/// <param name="RowCount">数据行数（不含表头）。</param>
public sealed record ExportFile(string FileName, byte[] Content, int RowCount);

/// <summary>
/// 导出当前筛选结果（F-K03、F-K09，契约 §7.5）：取当前用户的列表 Schema 校验请求 → 从行数据源读出不超过
/// <c>syncMaxRows</c> 行 → 格式化为显示文本 → 写 xlsx。Scoped。
/// </summary>
public sealed partial class ListExportService
{
    private readonly IListSchemaProvider _schemas;
    private readonly IListRowSource _rows;
    private readonly LocaleResources _texts;
    private readonly ExportValueFormatter _formatter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ListExportService> _logger;

    public ListExportService(
        IListSchemaProvider schemas,
        IListRowSource rows,
        LocaleResources texts,
        IOptions<ImportExportOptions> options,
        TimeProvider timeProvider,
        ILogger<ListExportService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _schemas = schemas;
        _rows = rows;
        _texts = texts;
        _formatter = new ExportValueFormatter(texts, TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone));
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// 导出。业务对象未登记或对当前用户不可见 → 404；无导出权限 → 403；请求不符合 Schema → 400；
    /// 结果超过 <c>export.syncMaxRows</c> 行 → 422 <c>kernel.export.too_many_rows</c>（ADR 0016 #5）。
    /// </summary>
    public async Task<Result<ExportFile>> ExportAsync(string objectCode, ExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);
        ArgumentNullException.ThrowIfNull(request);

        var schema = await _schemas.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (schema is null)
        {
            return AppError.NotFound($"业务对象 {objectCode} 不存在或不可见");
        }

        var planned = ExportPlanner.Plan(schema, request, _texts);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        var plan = planned.Value;
        var maxRows = schema.Export.SyncMaxRows;
        var query = new ListRowQuery
        {
            Schema = schema,
            Filters = plan.Filters,
            Sort = plan.Sort,
            Fields = [.. plan.Columns.Select(column => column.Field.Key)],
            Limit = maxRows + 1,
        };

        // 先读完再写文件：超限要在写出任何内容之前以错误返回；行数不超过 syncMaxRows，内存可控
        var rows = new List<IReadOnlyList<string?>>();
        await foreach (var record in _rows.ReadAsync(query, cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
            {
                return new AppError(ExportErrors.TooManyRows, new Dictionary<string, object?> { ["max"] = maxRows });
            }

            rows.Add([.. plan.Columns.Select(column => _formatter.Format(column.Field, record))]);
        }

        var title = Title(schema.ObjectCode);
        using var stream = new MemoryStream();
        await ListExcelWriter.WriteAsync(stream, title, plan.Columns, rows, cancellationToken).ConfigureAwait(false);

        LogExported(_logger, schema.ObjectCode, rows.Count, plan.Columns.Count);
        return new ExportFile(FileName(title, _timeProvider.GetUtcNow()), stream.ToArray(), rows.Count);
    }

    /// <summary>业务对象的显示名：资源键 <c>ui.{对象代码}.title</c>（docs/standards/05 §2），没有时退回对象代码。</summary>
    internal string Title(string objectCode) => _texts.Find($"ui.{objectCode}.title") ?? objectCode;

    /// <summary>下载文件名：<c>{显示名}_{yyyyMMddHHmmss}.xlsx</c>，时间按 <see cref="ImportExportOptions.TimeZone"/>。</summary>
    internal string FileName(string title, DateTimeOffset now)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['"', '<', '>', '|', ':', '*', '?', '\\', '/']).ToHashSet();
        var safe = new string([.. title.Select(character => invalid.Contains(character) ? '_' : character)]);
        var local = TimeZoneInfo.ConvertTime(now, _formatter.TimeZone);
        return $"{safe}_{local.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.xlsx";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "导出 {ObjectCode}：{RowCount} 行 × {ColumnCount} 列")]
    private static partial void LogExported(ILogger logger, string objectCode, int rowCount, int columnCount);
}
