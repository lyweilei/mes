using System.Globalization;
using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Logging;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;
using Platform.Kernel.Web;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>一次导入的结果。<see cref="Receipt"/> 仅在有失败行时给出（错误回执 xlsx）。</summary>
/// <param name="Total">数据行数（主表行；找不到主表行的明细行各算一行）。</param>
/// <param name="Succeeded">通过校验（试导入）或成功落库（正式导入）的行数。</param>
/// <param name="Failed">失败的行数。</param>
/// <param name="Committed">是否已落库（试导入、整批导入有错误行时为 <see langword="false"/>）。</param>
/// <param name="Receipt">错误回执 xlsx；没有失败行时为 <see langword="null"/>。</param>
internal sealed record ImportOutcome(int Total, int Succeeded, int Failed, bool Committed, byte[]? Receipt);

/// <summary>
/// 导入流水线（F-K09，ADR 0071）：读文件 → 按字段类型转换并校验表单规则 → 处理器校验业务规则 → 按模式落库 → 生成错误回执。
/// 一条「记录」是主表的一行连同它的明细行：任何一行有错整条记录失败。Scoped；在任务中心的后台任务里以提交人身份运行。
/// </summary>
internal sealed partial class ImportRunner(
    IEnumerable<IImportHandler> handlers,
    ImportMessages messages,
    ImportCellParser parser,
    ILogger<ImportRunner> logger)
{
    /// <summary>文件里的一行（主表行或明细行）及其结果。</summary>
    private sealed class Entry(int number, string?[] original)
    {
        public int Number { get; } = number;

        /// <summary>文件中该行的单元格文本（原数据，写回执用）。</summary>
        public string?[] Original { get; } = original;

        public List<string> Errors { get; } = [];

        public ParsedRow? Parsed { get; set; }

        /// <summary>该行没有自己的错误，但同一条记录失败而未导入。</summary>
        public bool Skipped { get; set; }
    }

    private sealed class Group(Entry main)
    {
        public Entry Main { get; } = main;

        public Dictionary<string, List<Entry>> Details { get; } = new(StringComparer.Ordinal);

        /// <summary>关联键的值（明细行据此找到所属记录）。</summary>
        public string? Key { get; init; }

        public ImportRecord? Record { get; set; }

        public bool HasErrors => Main.Errors.Count > 0 || Details.Values.Any(rows => rows.Any(row => row.Errors.Count > 0));
    }

    /// <summary>一个工作表读入后的表头与数据行。</summary>
    private sealed record SheetData(ImportSheet Sheet, string?[] Headers, int[] ColumnIndexes, int LinkIndex, List<(int Number, string?[] Cells)> Rows);

    public async Task<ImportOutcome> RunAsync(
        ImportPlan plan,
        byte[] file,
        string mode,
        bool dryRun,
        int maxRows,
        IJobContext job,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(job);

        var handler = handlers.FirstOrDefault(item => item.ObjectCode == plan.Definition.ObjectCode)
            ?? throw new InvalidOperationException($"导入对象 {plan.Definition.ObjectCode} 没有注册导入处理器。");

        var sheets = ReadSheets(plan, file, maxRows);
        var main = sheets[0];
        var groups = BuildGroups(plan, main);
        var orphans = AttachDetails(plan, groups, sheets.Skip(1));

        var total = groups.Count + orphans.Count;
        if (total == 0)
        {
            throw new JobFailedException($"error.{ImportErrors.NoRows.Code}");
        }

        var progressTotal = groups.Count * (dryRun ? 1 : 2);
        var processed = 0;
        await job.ReportProgressAsync(0, progressTotal, cancellationToken).ConfigureAwait(false);

        // 阶段一：处理器校验业务规则（引用解析、唯一性…）；内核已经校验过的行不再重复
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!group.HasErrors)
            {
                group.Record = BuildRecord(plan, group);
                await RunHandlerAsync(group, () => handler.ValidateAsync(group.Record!, cancellationToken), plan).ConfigureAwait(false);
            }

            await job.ReportProgressAsync(++processed, progressTotal, cancellationToken).ConfigureAwait(false);
        }

        var failedBeforeCommit = groups.Count(group => group.HasErrors) + orphans.Count;
        var committed = false;

        // 阶段二：落库。试导入不落库；整批导入有任何错误行则整批不落库
        if (!dryRun && !(mode == ImportModes.AllOrNothing && failedBeforeCommit > 0))
        {
            var pending = groups.Where(group => !group.HasErrors).ToList();
            if (mode == ImportModes.AllOrNothing)
            {
                committed = await SaveAllAsync(plan, handler, pending, cancellationToken).ConfigureAwait(false);
                processed += pending.Count;
                await job.ReportProgressAsync(processed, progressTotal, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                foreach (var group in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RunHandlerAsync(group, () => handler.SaveAsync(group.Record!, cancellationToken), plan).ConfigureAwait(false);
                    await job.ReportProgressAsync(++processed, progressTotal, cancellationToken).ConfigureAwait(false);
                }

                committed = true;
            }
        }
        else if (!dryRun)
        {
            // 整批导入有错误行：没有错误的行也没有导入，回执里要说明
            foreach (var group in groups.Where(group => !group.HasErrors))
            {
                MarkSkipped(group);
            }
        }

        var failedGroups = groups.Where(group => group.HasErrors).ToList();
        var failed = failedGroups.Count + orphans.Count;
        var succeeded = groups.Count - failedGroups.Count;
        var receipt = failed == 0
            ? null
            : await WriteReceiptAsync(plan, sheets, groups.Where(group => group.HasErrors || group.Main.Skipped).ToList(), orphans, cancellationToken).ConfigureAwait(false);

        LogImported(logger, plan.Definition.ObjectCode, mode, dryRun, total, succeeded, failed, committed);
        return new ImportOutcome(total, succeeded, failed, committed, receipt);
    }

    // ── 读文件 ──────────────────────────────────────────────────────────────

    private static List<SheetData> ReadSheets(ImportPlan plan, byte[] file, int maxRows)
    {
        IReadOnlyList<string> names;
        try
        {
            names = ImportWorkbook.SheetNames(file);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new JobFailedException($"error.{ImportErrors.FileInvalid.Code}", exception);
        }

        if (names.Count == 0)
        {
            throw new JobFailedException($"error.{ImportErrors.FileInvalid.Code}");
        }

        // 先按名称认领明细工作表，再把没认领到的按声明顺序分配给剩下的工作表，避免位置回退抢走别的明细表的工作表
        var planSheets = plan.Sheets.ToList();
        var assigned = new string?[planSheets.Count];
        assigned[0] = names[0];
        var used = new HashSet<string>(StringComparer.Ordinal) { names[0] };
        for (var index = 1; index < planSheets.Count; index++)
        {
            if (names.Contains(planSheets[index].Name) && used.Add(planSheets[index].Name))
            {
                assigned[index] = planSheets[index].Name;
            }
        }

        for (var index = 1; index < planSheets.Count; index++)
        {
            if (assigned[index] is null && index < names.Count && used.Add(names[index]))
            {
                assigned[index] = names[index];
            }
        }

        var result = new List<SheetData>();
        for (var index = 0; index < planSheets.Count; index++)
        {
            var sheet = planSheets[index];
            var name = assigned[index];
            if (name is null)
            {
                continue;
            }

            List<RawRow> rows;
            try
            {
                rows = ImportWorkbook.ReadSheet(file, name);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new JobFailedException($"error.{ImportErrors.FileInvalid.Code}", exception);
            }

            result.Add(ToSheetData(sheet, rows, maxRows, isMain: index == 0));
        }

        return result;
    }

    private static SheetData ToSheetData(ImportSheet sheet, List<RawRow> rows, int maxRows, bool isMain)
    {
        var header = rows.Count > 0 ? rows[0].Cells.Select(ImportCellParser.CellText).ToArray() : [];
        var normalized = header.Select(ImportPlanner.NormalizeHeader).ToArray();

        var indexes = new int[sheet.Columns.Count];
        var missing = new List<string>();
        for (var column = 0; column < sheet.Columns.Count; column++)
        {
            indexes[column] = Array.IndexOf(normalized, sheet.Columns[column].Header);
            if (indexes[column] < 0 && sheet.Columns[column].Required)
            {
                missing.Add(sheet.Columns[column].Header);
            }
        }

        var linkIndex = -1;
        if (sheet.LinkHeader is not null)
        {
            linkIndex = Array.IndexOf(normalized, sheet.LinkHeader);
            if (linkIndex < 0)
            {
                missing.Add(sheet.LinkHeader);
            }
        }

        if (missing.Count > 0)
        {
            throw new JobFailedException($"error.{ImportErrors.TemplateMismatch.Code}")
            {
                Args = new Dictionary<string, string>(StringComparer.Ordinal) { ["sheet"] = sheet.Name, ["columns"] = string.Join("、", missing) },
            };
        }

        var data = new List<(int, string?[])>();
        foreach (var row in rows.Skip(1))
        {
            var cells = row.Cells.Select(ImportCellParser.CellText).ToArray();
            if (cells.All(cell => cell is null))
            {
                continue;
            }

            if (isMain && data.Count >= maxRows)
            {
                throw new JobFailedException($"error.{ImportErrors.TooManyRows.Code}")
                {
                    Args = new Dictionary<string, string>(StringComparer.Ordinal) { ["max"] = maxRows.ToString(CultureInfo.InvariantCulture) },
                };
            }

            data.Add((row.Number, cells));
        }

        return new SheetData(sheet, header, indexes, linkIndex, data);
    }

    // ── 解析与分组 ──────────────────────────────────────────────────────────

    private List<Group> BuildGroups(ImportPlan plan, SheetData main)
    {
        var groups = new List<Group>();
        var keyColumn = plan.KeyColumn;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var hasDetails = plan.Details.Count > 0;

        foreach (var (number, cells) in main.Rows)
        {
            var entry = new Entry(number, cells);
            entry.Parsed = ParseRow(main, cells, entry, plan);

            if (keyColumn is not null)
            {
                var key = KeyOf(main, cells, keyColumn);
                if (key is null)
                {
                    if (hasDetails)
                    {
                        entry.Errors.Add(messages.Describe(FieldError.Validation(keyColumn.Field.Key, "validation.required"), Label(plan)));
                    }
                }
                else if (!seen.TryAdd(key, number))
                {
                    entry.Errors.Add(messages.Format("ui.kernel.import.row.duplicate_key", ("field", keyColumn.Header), ("value", key), ("row", seen[key])));
                }
            }

            groups.Add(new Group(entry) { Key = keyColumn is null ? null : KeyOf(main, cells, keyColumn) });
        }

        return groups;
    }

    /// <summary>把明细行挂到所属的主表记录；找不到主表行的明细行返回（回执单独列出）。</summary>
    private List<(ImportSheet Sheet, Entry Entry)> AttachDetails(ImportPlan plan, List<Group> groups, IEnumerable<SheetData> detailSheets)
    {
        var orphans = new List<(ImportSheet, Entry)>();
        var keyColumn = plan.KeyColumn;
        if (keyColumn is null)
        {
            return orphans;
        }

        var byKey = new Dictionary<string, Group>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group.Key is not null)
            {
                byKey.TryAdd(group.Key, group);
            }
        }

        foreach (var data in detailSheets)
        {
            foreach (var (number, cells) in data.Rows)
            {
                var entry = new Entry(number, cells);
                entry.Parsed = ParseRow(data, cells, entry, plan);
                var link = data.LinkIndex >= 0 && data.LinkIndex < cells.Length ? cells[data.LinkIndex] : null;
                if (link is null)
                {
                    entry.Errors.Add(messages.Describe(FieldError.Validation(data.Sheet.LinkHeader!, "validation.required"), field => field));
                    orphans.Add((data.Sheet, entry));
                }
                else if (!byKey.TryGetValue(link, out var group))
                {
                    entry.Errors.Add(messages.Format("ui.kernel.import.row.master_missing", ("field", data.Sheet.LinkHeader), ("value", link)));
                    orphans.Add((data.Sheet, entry));
                }
                else
                {
                    if (!group.Details.TryGetValue(data.Sheet.Key!, out var rows))
                    {
                        group.Details[data.Sheet.Key!] = rows = [];
                    }

                    rows.Add(entry);
                }
            }
        }

        // 明细行数限制与明细行错误对主表的提示
        foreach (var group in groups)
        {
            foreach (var sheet in plan.Details)
            {
                var rows = group.Details.GetValueOrDefault(sheet.Key!) ?? [];
                if (sheet.Detail?.MinRows is { } min && rows.Count < min)
                {
                    group.Main.Errors.Add(messages.Format("ui.kernel.import.row.detail_min_rows", ("sheet", sheet.Name), ("min", min)));
                }

                if (sheet.Detail?.MaxRows is { } max && rows.Count > max)
                {
                    group.Main.Errors.Add(messages.Format("ui.kernel.import.row.detail_max_rows", ("sheet", sheet.Name), ("max", max)));
                }

                var bad = rows.Where(row => row.Errors.Count > 0).Select(row => row.Number).ToList();
                if (bad.Count > 0)
                {
                    group.Main.Errors.Add(messages.Format(
                        "ui.kernel.import.row.detail_failed",
                        ("sheet", sheet.Name),
                        ("rows", string.Join("、", bad.Take(10)) + (bad.Count > 10 ? "…" : string.Empty))));
                }
            }
        }

        return orphans;
    }

    private static string? KeyOf(SheetData data, string?[] cells, ImportColumn column)
    {
        var index = data.ColumnIndexes[data.Sheet.Columns.ToList().IndexOf(column)];
        return index >= 0 && index < cells.Length ? cells[index] : null;
    }

    private ParsedRow ParseRow(SheetData data, string?[] cells, Entry entry, ImportPlan plan)
    {
        var columnCells = data.ColumnIndexes.Select(index => index >= 0 && index < cells.Length ? cells[index] : null).ToList();
        var parsed = parser.Parse(data.Sheet.Columns, columnCells);
        var labels = data.Sheet.Key is null ? Label(plan) : DetailLabel(data.Sheet);
        foreach (var error in parsed.Errors)
        {
            entry.Errors.Add(messages.Describe(error, labels));
        }

        return parsed;
    }

    private static Func<string, string> Label(ImportPlan plan) => key => plan.Main.Columns.FirstOrDefault(column => column.Field.Key == key)?.Header ?? key;

    private static Func<string, string> DetailLabel(ImportSheet sheet) => key => sheet.Columns.FirstOrDefault(column => column.Field.Key == key)?.Header ?? key;

    private static ImportRecord BuildRecord(ImportPlan plan, Group group)
    {
        var details = new Dictionary<string, IReadOnlyList<ImportRecord>>(StringComparer.Ordinal);
        foreach (var sheet in plan.Details)
        {
            var rows = group.Details.GetValueOrDefault(sheet.Key!) ?? [];
            if (rows.Count > 0)
            {
                details[sheet.Key!] = [.. rows.Select(row => new ImportRecord(row.Number) { Values = row.Parsed!.Values, References = row.Parsed.References })];
            }
        }

        return new ImportRecord(group.Main.Number)
        {
            Values = group.Main.Parsed!.Values,
            References = group.Main.Parsed.References,
            Details = details,
        };
    }

    // ── 处理器调用 ──────────────────────────────────────────────────────────

    private async Task RunHandlerAsync(Group group, Func<Task<Result>> call, ImportPlan plan)
    {
        try
        {
            var result = await call().ConfigureAwait(false);
            if (result.IsFailure)
            {
                foreach (var text in messages.Describe(result.Error, HandlerLabel(plan)))
                {
                    group.Main.Errors.Add(text);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 单条记录的意外失败不拖垮整个任务：记日志，回执里给通用文案
            LogRowFailed(logger, exception, plan.Definition.ObjectCode, group.Main.Number);
            group.Main.Errors.Add(messages.Format("ui.kernel.import.row.unexpected"));
        }
    }

    private async Task<bool> SaveAllAsync(ImportPlan plan, IImportHandler handler, List<Group> pending, CancellationToken cancellationToken)
    {
        if (pending.Count == 0)
        {
            return true;
        }

        string[] reasons;
        try
        {
            var result = await handler.SaveAllAsync([.. pending.Select(group => group.Record!)], cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return true;
            }

            reasons = [.. messages.Describe(result.Error, HandlerLabel(plan))];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRowFailed(logger, exception, plan.Definition.ObjectCode, 0);
            reasons = [messages.Format("ui.kernel.import.row.unexpected")];
        }

        // 事务整体回滚：每一条都标记为失败，原因是整批保存失败
        var reason = messages.Format("ui.kernel.import.row.batch_failed", ("reason", string.Join(ImportMessages.Separator, reasons)));
        foreach (var group in pending)
        {
            group.Main.Errors.Add(reason);
        }

        return false;
    }

    private static Func<string, string> HandlerLabel(ImportPlan plan) => key =>
    {
        // 明细行错误的字段路径：{子表键}.{字段键}；其余为主表字段键
        var dot = key.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && plan.Details.FirstOrDefault(sheet => sheet.Key == key[..dot]) is { } sheet)
        {
            var column = sheet.Columns.FirstOrDefault(item => item.Field.Key == key[(dot + 1)..]);
            return column is null ? $"{sheet.Name}.{key[(dot + 1)..]}" : $"{sheet.Name}.{column.Header}";
        }

        return plan.Main.Columns.FirstOrDefault(column => column.Field.Key == key)?.Header ?? key;
    };

    private static void MarkSkipped(Group group)
    {
        group.Main.Skipped = true;
        foreach (var row in group.Details.Values.SelectMany(rows => rows))
        {
            row.Skipped = true;
        }
    }

    // ── 错误回执 ────────────────────────────────────────────────────────────

    /// <summary>错误回执：失败（或整批导入时未导入）的记录连同明细行，原数据后追加「行号 / 导入结果 / 错误原因」三列，可修正后重新上传。</summary>
    private async Task<byte[]> WriteReceiptAsync(
        ImportPlan plan,
        List<SheetData> sheets,
        List<Group> groups,
        List<(ImportSheet Sheet, Entry Entry)> orphans,
        CancellationToken cancellationToken)
    {
        var rowHeader = messages.Format("ui.kernel.import.receipt.row");
        var resultHeader = messages.Format("ui.kernel.import.receipt.result");
        var errorHeader = messages.Format("ui.kernel.import.receipt.error");

        var output = new List<WorkbookSheet>();
        foreach (var data in sheets)
        {
            var entries = data.Sheet.Key is null
                ? groups.Select(group => group.Main).ToList()
                : [.. groups.SelectMany(group => group.Details.GetValueOrDefault(data.Sheet.Key) ?? []), .. orphans.Where(orphan => orphan.Sheet.Key == data.Sheet.Key).Select(orphan => orphan.Entry)];
            // 没有失败行的工作表也保留表头：重新上传时读取按位置对应工作表，缺了会错位
            var width = entries.Count == 0 ? data.Headers.Length : Math.Max(data.Headers.Length, entries.Max(entry => entry.Original.Length));
            var headers = Enumerable.Range(0, width).Select(index => index < data.Headers.Length ? data.Headers[index] ?? string.Empty : string.Empty).ToList();
            while (headers.Count > 0 && headers[^1].Length == 0 && entries.All(entry => entry.Original.Length < headers.Count || entry.Original[headers.Count - 1] is null))
            {
                headers.RemoveAt(headers.Count - 1);
            }

            var columns = headers.Count;
            var rows = entries.OrderBy(entry => entry.Number).Select(entry =>
            {
                var cells = new List<string?>(columns + 3);
                for (var index = 0; index < columns; index++)
                {
                    cells.Add(index < entry.Original.Length ? entry.Original[index] : null);
                }

                cells.Add(entry.Number.ToString(CultureInfo.InvariantCulture));
                cells.Add(messages.Format(entry.Errors.Count > 0 ? "ui.kernel.import.result.failed" : "ui.kernel.import.result.not_imported"));
                cells.Add(string.Join(ImportMessages.Separator, entry.Errors));
                return (IReadOnlyList<string?>)cells;
            }).ToList();

            output.Add(new WorkbookSheet(data.Sheet.Name, [.. headers, rowHeader, resultHeader, errorHeader], rows));
        }

        using var stream = new MemoryStream();
        await ImportWorkbook.WriteAsync(stream, output, cancellationToken).ConfigureAwait(false);
        return stream.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "导入 {ObjectCode}：模式 {Mode}，试导入 {DryRun}，共 {Total} 行，成功 {Succeeded}，失败 {Failed}，已落库 {Committed}")]
    private static partial void LogImported(ILogger logger, string objectCode, string mode, bool dryRun, int total, int succeeded, int failed, bool committed);

    [LoggerMessage(Level = LogLevel.Error, Message = "导入 {ObjectCode} 第 {Row} 行处理器抛出异常")]
    private static partial void LogRowFailed(ILogger logger, Exception exception, string objectCode, int row);
}
