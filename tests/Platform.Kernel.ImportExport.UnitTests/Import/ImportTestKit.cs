using BuildingBlocks.Errors;
using Platform.Kernel.ImportExport.Import;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Import;

/// <summary>导入测试的公共工具：按契约样例生成导入计划与 xlsx 文件。</summary>
internal static class ImportTestKit
{
    public const string LinkKey = "__link";

    public static ImportPlan MaterialPlan() =>
        ImportPlanner.Build(new ImportObjectDefinition("basedata.material"), TestData.Read<FormSchema>("material.form.json"), TestData.MaterialTitle, TestData.Texts);

    public static ImportPlan BomPlan() =>
        ImportPlanner.Build(new ImportObjectDefinition("basedata.bom") { KeyField = "code" }, TestData.Read<FormSchema>("bom.form.json"), "BOM", TestData.Texts);

    public static string Header(ImportSheet sheet, string fieldKey) => sheet.Columns.First(column => column.Field.Key == fieldKey).Header;

    /// <summary>生成一个工作表：<paramref name="rows"/> 的键是字段键（<see cref="LinkKey"/> 为明细的关联列），值为单元格文本。</summary>
    public static WorkbookSheet Sheet(ImportSheet sheet, params (string Key, string? Value)[][] rows)
    {
        var headers = new List<string>();
        var keys = new List<string>();
        if (sheet.LinkHeader is not null)
        {
            headers.Add(sheet.LinkHeader + "*");
            keys.Add(LinkKey);
        }

        foreach (var column in sheet.Columns)
        {
            headers.Add(ImportPlanner.DisplayHeader(column));
            keys.Add(column.Field.Key);
        }

        return new WorkbookSheet(sheet.Name, headers, [.. rows.Select(row => (IReadOnlyList<string?>)[.. keys.Select(key => row.FirstOrDefault(cell => cell.Key == key).Value)])]);
    }

    public static async Task<byte[]> FileAsync(params WorkbookSheet[] sheets)
    {
        using var stream = new MemoryStream();
        await ImportWorkbook.WriteAsync(stream, sheets, CancellationToken.None);
        return stream.ToArray();
    }

    public static ImportRunner Runner(FakeImportHandler handler) =>
        new([handler], new ImportMessages(TestData.Texts), new ImportCellParser(TestData.Texts, TestData.Shanghai), Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportRunner>.Instance);
}

/// <summary>导入处理器的假实现：记录收到的调用，按名称规则决定失败。</summary>
internal sealed class FakeImportHandler(string objectCode) : IImportHandler
{
    public string ObjectCode => objectCode;

    public List<ImportRecord> Validated { get; } = [];

    public List<ImportRecord> Saved { get; } = [];

    public int SaveAllCalls { get; private set; }

    /// <summary>字段键，其值以 <c>reject</c> 开头的记录在校验时被拒绝。</summary>
    public string RejectKey { get; init; } = "name";

    /// <summary>落库时抛出异常的记录行号。</summary>
    public int? ThrowOnSaveRow { get; init; }

    /// <summary><see cref="SaveAllAsync"/> 失败。</summary>
    public bool FailSaveAll { get; init; }

    public Task<Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        Validated.Add(record);
        var rejected = record.Values.TryGetValue(RejectKey, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString()!.StartsWith("reject", StringComparison.Ordinal);
        return Task.FromResult(rejected ? Result.Fail(new AppError(Rejected)) : Result.Ok());
    }

    public Task<Result> SaveAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        if (record.RowNumber == ThrowOnSaveRow)
        {
            throw new InvalidOperationException("模拟意外失败");
        }

        Saved.Add(record);
        return Task.FromResult(Result.Ok());
    }

    public Task<Result> SaveAllAsync(IReadOnlyList<ImportRecord> records, CancellationToken cancellationToken)
    {
        SaveAllCalls++;
        if (FailSaveAll)
        {
            return Task.FromResult(Result.Fail(new AppError(Rejected)));
        }

        Saved.AddRange(records);
        return Task.FromResult(Result.Ok());
    }

    public static ErrorCode Rejected { get; } = new("kernel.import.rejected_for_test", ErrorKind.BusinessRule);
}

/// <summary>任务上下文的假实现：只记录进度。</summary>
internal sealed class FakeJobContext : IJobContext
{
    public List<(long Processed, long Total)> Progress { get; } = [];

    public Guid TaskId => Guid.Empty;

    public string PayloadJson => "{}";

    public T GetPayload<T>() => throw new NotSupportedException();

    public Task ReportProgressAsync(long processed, long total, CancellationToken cancellationToken)
    {
        Progress.Add((processed, total));
        return Task.CompletedTask;
    }

    public void SetResult(string resultJson)
    {
    }

    public Task SaveResultFileAsync(string fileName, string contentType, Stream content, CancellationToken cancellationToken) => Task.CompletedTask;
}
