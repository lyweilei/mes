using System.IO.Compression;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Export;

/// <summary>xlsx 写出后能用 MiniExcel 原样读回。</summary>
public class ListExcelWriterTests
{
    private static readonly IReadOnlyList<ExportColumn> _columns =
    [
        new(Field("code"), "物料编码", 140),
        new(Field("name"), "名称", null),
        new(Field("ext.name"), "名称", null),
    ];

    [Fact]
    public async Task Write_ThenRead_RoundTripsHeadersAndText()
    {
        var content = await WriteAsync("物料",
        [
            ["0012", "底板", null],
            ["=1+1", "侧板", "12.500000"],
        ]);

        // 同名表头可以并存；以 0 开头的编码、看起来像公式的文本、小数都按文本原样保留
        TestData.ReadSheet(content).ShouldBe(
        [
            ["物料编码", "名称", "名称"],
            ["0012", "底板", null],
            ["=1+1", "侧板", "12.500000"],
        ]);
        TestData.SheetNames(content).ShouldBe(["物料"]);
    }

    [Fact]
    public async Task Write_TextThatLooksLikeFormula_IsNotWrittenAsFormula()
    {
        var content = await WriteAsync("物料", [["=HYPERLINK(\"http://example.com\")", null, null]]);

        using var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        xml.ShouldNotContain("<x:f>");
        xml.ShouldNotContain("<f>");
    }

    [Fact]
    public async Task Write_WithoutRows_StillHasHeader()
    {
        var content = await WriteAsync("物料", []);

        TestData.ReadSheet(content).ShouldBe([["物料编码", "名称", "名称"]]);
    }

    [Theory]
    [InlineData("物料/半成品[1]", "物料半成品1")]
    [InlineData("", "Sheet1")]
    [InlineData("一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十一二", "一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十一")]
    public void SheetName_IsSanitized(string title, string expected)
    {
        ListExcelWriter.SheetName(title).ShouldBe(expected);
    }

    private static async Task<byte[]> WriteAsync(string sheetName, IReadOnlyList<IReadOnlyList<string?>> rows)
    {
        using var stream = new MemoryStream();
        await ListExcelWriter.WriteAsync(stream, sheetName, _columns, rows, TestContext.Current.CancellationToken);
        return stream.ToArray();
    }

    private static ListFieldSchema Field(string key) =>
        new() { Key = key, Type = FieldType.Text, Source = key.StartsWith("ext.", StringComparison.Ordinal) ? FieldSource.Custom : FieldSource.System, Label = key };
}
