using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using MiniExcelLib;
using MiniExcelLib.OpenXml;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.UnitTests;

/// <summary>契约样例（docs/contracts/samples，构建时复制到 ContractSamples/）与测试用的资源文案。</summary>
internal static class TestData
{
    public const string MaterialTitle = "物料";

    private static readonly JsonSerializerOptions _strict = new(SchemaJson.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>嵌入的前端资源文件，外加对象显示名 <c>ui.basedata.material.title</c>（文件名与工作表名用）。</summary>
    public static LocaleResources Texts { get; } = CreateTexts();

    public static TimeZoneInfo Shanghai { get; } = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");

    public static ListSchema MaterialList => Read<ListSchema>("material.list.json");

    public static ExportRequest MaterialExportRequest => Read<ExportRequest>("material.export-request.json");

    public static IReadOnlyList<RecordData> MaterialRows => Read<ListQueryResponse>("material.query-response.json").Items;

    public static T Read<T>(string fileName) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContractSamples", fileName)), _strict)
        ?? throw new InvalidOperationException($"样例 {fileName} 为空");

    public static T Json<T>(string json) => JsonSerializer.Deserialize<T>(json, _strict)!;

    /// <summary>用 MiniExcel 读回工作表：每行按列顺序给出单元格文本（含表头行）。</summary>
    public static List<string?[]> ReadSheet(byte[] content)
    {
        using var stream = new MemoryStream(content);
        return [.. MiniExcelV2.Importers.GetOpenXmlImporter()
            .Query(stream, false, null!, "A1", (OpenXmlConfiguration)null!, false)
            .Cast<IDictionary<string, object?>>()
            .Select(row => row.Values.Select(value => value?.ToString()).ToArray())];
    }

    public static List<string> SheetNames(byte[] content)
    {
        using var stream = new MemoryStream(content);
        return MiniExcelV2.Importers.GetOpenXmlImporter().GetSheetNames(stream, leaveOpen: false);
    }

    private static LocaleResources CreateTexts()
    {
        var embedded = LocaleResources.LoadEmbedded();
        var texts = embedded.Keys.ToDictionary(key => key, embedded.Text, StringComparer.Ordinal);
        texts["ui.basedata.material.title"] = MaterialTitle;
        return new LocaleResources(texts);
    }
}

/// <summary>列表 Schema 的假实现：固定返回给定的 Schema。</summary>
internal sealed class FakeSchemaProvider(ListSchema? schema) : IListSchemaProvider
{
    public List<string> Requested { get; } = [];

    public Task<ListSchema?> GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        Requested.Add(objectCode);
        return Task.FromResult(schema is not null && schema.ObjectCode == objectCode ? schema : null);
    }
}

/// <summary>行数据源的假实现：按 <see cref="ListRowQuery.Limit"/> 截断给定的行，并记下收到的查询。</summary>
internal sealed class FakeRowSource(IEnumerable<RecordData> rows) : IListRowSource
{
    public ListRowQuery? LastQuery { get; private set; }

    public int Enumerated { get; private set; }

    public async IAsyncEnumerable<RecordData> ReadAsync(ListRowQuery query, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        LastQuery = query;
        foreach (var row in query.Limit is { } limit ? rows.Take(limit) : rows)
        {
            await Task.Yield();
            Enumerated++;
            yield return row;
        }
    }

    /// <summary>生成 <paramref name="count"/> 行只有编码的物料。</summary>
    public static IEnumerable<RecordData> Generate(int count) => Enumerable.Range(1, count).Select(index => new RecordData
    {
        Id = Guid.CreateVersion7(),
        Values = new Dictionary<string, JsonElement> { ["code"] = JsonSerializer.SerializeToElement($"M-{index:D5}") },
    });
}
