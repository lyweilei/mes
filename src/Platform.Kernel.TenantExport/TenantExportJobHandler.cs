using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Attachments;
using Platform.Kernel.Auditing;
using Platform.Kernel.Data;
using Platform.Kernel.Jobs;
using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;

namespace Platform.Kernel.TenantExport;

/// <summary>
/// 后台全量导出任务（BE-407，ADR 0090）：以申请人身份、在租户上下文里运行，把当前租户<b>全部业务对象</b>的数据逐表写成 CSV，
/// 连同全部已就绪附件打成一个 zip，作为任务结果文件保存（用户在任务中心下载，地址短时有效，结果保留期同任务中心）。
/// 租户隔离靠业务表的 RLS 与全局过滤器（读在模块的租户事务内，不写 tenant_id 条件）；zip 先写到临时文件再上传，内存占用与数据量无关。
/// </summary>
internal sealed partial class TenantExportJobHandler(IServiceProvider services) : IJobHandler
{
    public const string JobType = "kernel.tenant_export";

    /// <summary>每读这么多行上报一次进度（上报本身有节流，这里只是避免过于频繁地进入上报）。</summary>
    private const int ProgressEveryRows = 500;

    private const int AttachmentPageSize = 200;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [GeneratedRegex("^[a-z_][a-z0-9_]*\\.[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TableNamePattern();

    public string Type => JobType;

    public async Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var registry = services.GetRequiredService<IBusinessObjectRegistry>();
        var attachments = services.GetRequiredService<IAttachmentExportSource>();
        var storage = services.GetRequiredService<IObjectStorage>();
        var timeProvider = services.GetRequiredService<TimeProvider>();

        var summary = new ExportSummary();
        var tempPath = Path.Combine(Path.GetTempPath(), $"tenant-export-{context.TaskId:N}.zip");
        await using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous))
        {
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
            {
                await WriteDataAsync(context, zip, registry, summary, cancellationToken).ConfigureAwait(false);
                await WriteAttachmentsAsync(context, zip, attachments, storage, summary, cancellationToken).ConfigureAwait(false);
                await WriteManifestAsync(zip, timeProvider, summary, cancellationToken).ConfigureAwait(false);
            }

            file.Seek(0, SeekOrigin.Begin);
            var stamp = timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            await context.SaveResultFileAsync($"tenant-data-export_{stamp}.zip", "application/zip", file, cancellationToken).ConfigureAwait(false);
        }

        context.SetResult(JsonSerializer.Serialize(summary.ToResult(), _json));
        if (services.GetService<IAuditLog>() is { } audit)
        {
            await audit.WriteAsync(
                new AuditEntry
                {
                    Category = AuditCategories.ImportExport,
                    Action = AuditActions.Export,
                    ObjectCode = TenantExportService.ObjectCode,
                    Detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"phase=completed; task={context.TaskId}; tables={summary.Tables.Count}; rows={summary.Rows}; attachments={summary.Attachments}; missing={summary.MissingAttachments}"),
                },
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WriteDataAsync(IJobContext context, ZipArchive zip, IBusinessObjectRegistry registry, ExportSummary summary, CancellationToken cancellationToken)
    {
        // 明细行对象也是已登记的业务对象，各有自己的表；同一张表只导一次
        var seenTables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in registry.All)
        {
            if (!seenTables.Add(definition.TableName))
            {
                continue;
            }

            var rows = await WriteTableAsync(context, zip, definition, summary.Rows, cancellationToken).ConfigureAwait(false);
            summary.Rows += rows.Count;
            summary.Tables.Add(new TableSummary(definition.Code, definition.TableName, rows.Count, rows.Columns));
            await context.ReportProgressAsync(summary.Rows + summary.Attachments, 0, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(long Count, IReadOnlyList<string> Columns)> WriteTableAsync(
        IJobContext context, ZipArchive zip, BusinessObjectDefinition definition, long rowsBefore, CancellationToken cancellationToken)
    {
        if (!TableNamePattern().IsMatch(definition.TableName))
        {
            throw new InvalidOperationException($"业务对象 {definition.Code} 的表名 {definition.TableName} 不合法。");
        }

        var schema = definition.TableName.Split('.')[0];
        var db = services.GetKeyedService<TenantDbContext>(schema)
            ?? throw new InvalidOperationException($"schema {schema} 没有注册租户上下文，无法导出 {definition.TableName}。");

        var entry = zip.CreateEntry(ExportEntryNames.Data(definition.Code), CompressionLevel.Optimal);
        await using var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var csv = new CsvWriter(entryStream);

        // 表名已由正则限定为 schema.table 的小写标识符（来自代码声明，不来自用户输入）
        var sql = string.Create(CultureInfo.InvariantCulture, $"SELECT * FROM {definition.TableName}");
        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("全量导出必须在事务内读取（RLS）。");
                await using var reader = await connection.ExecuteReaderAsync(new CommandDefinition(sql, transaction: transaction, cancellationToken: token)).ConfigureAwait(false);

                // tenant_id 是租户标识，对租户自己的备份没有意义，不导出
                var ordinals = Enumerable.Range(0, reader.FieldCount)
                    .Where(index => !string.Equals(reader.GetName(index), "tenant_id", StringComparison.Ordinal))
                    .ToList();
                var columns = ordinals.Select(reader.GetName).ToList();
                await csv.WriteRowAsync(columns, token).ConfigureAwait(false);

                long count = 0;
                var cells = new string[ordinals.Count];
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    for (var index = 0; index < ordinals.Count; index++)
                    {
                        cells[index] = CellFormatter.Format(reader.IsDBNull(ordinals[index]) ? null : reader.GetValue(ordinals[index]));
                    }

                    await csv.WriteRowAsync(cells, token).ConfigureAwait(false);
                    count++;
                    if (count % ProgressEveryRows == 0)
                    {
                        await context.ReportProgressAsync(rowsBefore + count, 0, token).ConfigureAwait(false);
                    }
                }

                return (count, (IReadOnlyList<string>)columns);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteAttachmentsAsync(
        IJobContext context, ZipArchive zip, IAttachmentExportSource source, IObjectStorage storage, ExportSummary summary, CancellationToken cancellationToken)
    {
        var index = new List<AttachmentIndexEntry>();
        Guid? cursor = null;
        while (true)
        {
            var page = await source.ListReadyAsync(cursor, AttachmentPageSize, cancellationToken).ConfigureAwait(false);
            if (page.Count == 0)
            {
                break;
            }

            foreach (var item in page)
            {
                var entryName = ExportEntryNames.Attachment(item.ObjectCode, item.Id, item.FileName);
                var found = await CopyAttachmentAsync(zip, storage, item, entryName, cancellationToken).ConfigureAwait(false);
                index.Add(new AttachmentIndexEntry(item.Id, item.ObjectCode, item.FileName, item.Size, found ? entryName : null));
                summary.Attachments++;
                if (!found)
                {
                    summary.MissingAttachments++;
                }

                await context.ReportProgressAsync(summary.Rows + summary.Attachments, 0, cancellationToken).ConfigureAwait(false);
            }

            cursor = page[^1].Id;
        }

        // 附件清单：原始文件名、所属对象与包内路径（对象存储里找不到文件的路径为空，便于核对）
        var entry = zip.CreateEntry("attachments/index.csv", CompressionLevel.Optimal);
        await using var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var csv = new CsvWriter(entryStream);
        await csv.WriteRowAsync(["id", "object_code", "file_name", "size", "path"], cancellationToken).ConfigureAwait(false);
        foreach (var row in index)
        {
            await csv.WriteRowAsync(
                [row.Id.ToString("D", CultureInfo.InvariantCulture), row.ObjectCode, row.FileName, row.Size.ToString(CultureInfo.InvariantCulture), row.Path ?? string.Empty],
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> CopyAttachmentAsync(ZipArchive zip, IObjectStorage storage, AttachmentExportItem item, string entryName, CancellationToken cancellationToken)
    {
        Stream source;
        try
        {
            source = await storage.OpenReadAsync(item.StorageKey, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            // 元信息在、文件已不在（对象存储被清理）：记入清单，不让整个导出失败
            return false;
        }

        await using (source.ConfigureAwait(false))
        {
            // 附件多为已压缩的图片 / PDF / Office 文件，只存储不再压缩
            var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression);
            await using var target = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private static async Task WriteManifestAsync(ZipArchive zip, TimeProvider timeProvider, ExportSummary summary, CancellationToken cancellationToken)
    {
        var manifest = new
        {
            formatVersion = 1,
            generatedAt = timeProvider.GetUtcNow(),
            tables = summary.Tables.Select(table => new { objectCode = table.ObjectCode, table = table.Table, file = ExportEntryNames.Data(table.ObjectCode), rows = table.Rows, columns = table.Columns }),
            attachments = new { total = summary.Attachments, missing = summary.MissingAttachments, index = "attachments/index.csv" },
        };

        var entry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
        await using var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await JsonSerializer.SerializeAsync(entryStream, manifest, _json, cancellationToken).ConfigureAwait(false);
    }

    private sealed record AttachmentIndexEntry(Guid Id, string ObjectCode, string FileName, long Size, string? Path);

    private sealed record TableSummary(string ObjectCode, string Table, long Rows, IReadOnlyList<string> Columns);

    private sealed class ExportSummary
    {
        public List<TableSummary> Tables { get; } = [];

        public long Rows { get; set; }

        public long Attachments { get; set; }

        public long MissingAttachments { get; set; }

        public TenantExportResult ToResult() => new(Tables.Count, Rows, Attachments, MissingAttachments);
    }
}

/// <summary>全量导出任务的结果摘要（任务中心 <c>result</c> 里的 JSON，camelCase）。</summary>
/// <param name="Tables">导出的表数。</param>
/// <param name="Rows">数据行总数。</param>
/// <param name="Attachments">附件总数（含找不到文件的）。</param>
/// <param name="MissingAttachments">元信息存在但文件已不在对象存储里的附件数。</param>
public sealed record TenantExportResult(int Tables, long Rows, long Attachments, long MissingAttachments);
