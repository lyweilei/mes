using BuildingBlocks.Errors;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Platform.Kernel.Errors;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Export;

/// <summary>导出当前筛选结果：Schema → 行数据源 → 显示文本 → xlsx；同步上限（ADR 0016）。</summary>
public class ListExportServiceTests
{
    private const string ObjectCode = "basedata.material";

    private static readonly DateTimeOffset _now = new(2026, 12, 10, 1, 2, 3, TimeSpan.Zero);

    [Fact]
    public async Task Export_SampleRequest_WritesDisplayTextsInRequestedColumnOrder()
    {
        var source = new FakeRowSource(TestData.MaterialRows);

        var file = (await CreateService(TestData.MaterialList, source).ExportAsync(ObjectCode, TestData.MaterialExportRequest, TestContext.Current.CancellationToken)).Value;

        file.RowCount.ShouldBe(2);
        file.FileName.ShouldBe("物料_20261210090203.xlsx");
        TestData.SheetNames(file.Content).ShouldBe([TestData.MaterialTitle]);
        TestData.ReadSheet(file.Content).ShouldBe(
        [
            ["物料编码", "物料名称", "物料分类", "计量单位", "客户料号", "状态"],
            ["M-0102", "侧板", "结构件", "个", "XA-102", "启用"],
            ["M-0101", "底板", "结构件", "个", "XA-101", "草稿"],
        ]);
    }

    [Fact]
    public async Task Export_PassesValidatedQueryToRowSource()
    {
        var source = new FakeRowSource(TestData.MaterialRows);
        var request = TestData.MaterialExportRequest with { Sort = null };

        await CreateService(TestData.MaterialList, source).ExportAsync(ObjectCode, request, TestContext.Current.CancellationToken);

        var query = source.LastQuery.ShouldNotBeNull();
        query.Schema.ObjectCode.ShouldBe(ObjectCode);
        query.Filters.ShouldBe(request.Filters!);
        query.Sort.ShouldBe(TestData.MaterialList.DefaultSort!);
        query.Fields.ShouldBe(request.Columns!);
        query.Limit.ShouldBe(TestData.MaterialList.Export.SyncMaxRows + 1);
    }

    [Fact]
    public async Task Export_RowsUpToSyncMax_ReturnsFile()
    {
        var source = new FakeRowSource(FakeRowSource.Generate(3));

        var file = (await CreateService(WithSyncMax(3), source).ExportAsync(ObjectCode, new ExportRequest { Columns = ["code"] }, TestContext.Current.CancellationToken)).Value;

        file.RowCount.ShouldBe(3);
        TestData.ReadSheet(file.Content).Select(row => row[0]).ShouldBe(["物料编码", "M-00001", "M-00002", "M-00003"]);
    }

    [Fact]
    public async Task Export_RowsOverSyncMax_IsRejectedWithoutReadingFurther()
    {
        var source = new FakeRowSource(FakeRowSource.Generate(10));

        var error = (await CreateService(WithSyncMax(3), source).ExportAsync(ObjectCode, new ExportRequest(), TestContext.Current.CancellationToken)).Error;

        error.Code.ShouldBe(ExportErrors.TooManyRows);
        error.Args["max"].ShouldBe(3);
        source.Enumerated.ShouldBe(4);
    }

    [Fact]
    public async Task Export_NoRows_ReturnsHeaderOnly()
    {
        var file = (await CreateService(TestData.MaterialList, new FakeRowSource([])).ExportAsync(ObjectCode, new ExportRequest { Columns = ["code", "status"] }, TestContext.Current.CancellationToken)).Value;

        file.RowCount.ShouldBe(0);
        TestData.ReadSheet(file.Content).ShouldBe([["物料编码", "状态"]]);
    }

    [Fact]
    public async Task Export_UnknownObject_IsNotFound()
    {
        var source = new FakeRowSource(TestData.MaterialRows);

        var error = (await CreateService(TestData.MaterialList, source).ExportAsync("basedata.unknown", new ExportRequest(), TestContext.Current.CancellationToken)).Error;

        error.Code.ShouldBe(CommonErrors.NotFound);
        source.LastQuery.ShouldBeNull();
    }

    [Fact]
    public async Task Export_Disabled_IsForbiddenBeforeReadingRows()
    {
        var source = new FakeRowSource(TestData.MaterialRows);
        var schema = TestData.MaterialList with { Export = new ExportOptions { Enabled = false, SyncMaxRows = 5000 } };

        var error = (await CreateService(schema, source).ExportAsync(ObjectCode, new ExportRequest(), TestContext.Current.CancellationToken)).Error;

        error.Code.ShouldBe(PermErrors.FunctionDenied);
        source.LastQuery.ShouldBeNull();
    }

    [Fact]
    public void Title_WithoutResource_FallsBackToObjectCode()
    {
        var service = CreateService(TestData.MaterialList, new FakeRowSource([]), new Web.LocaleResources(new Dictionary<string, string>()));

        service.Title("basedata.material").ShouldBe("basedata.material");
        service.FileName("物料/半成品", _now).ShouldBe("物料_半成品_20261210090203.xlsx");
    }

    internal static ListExportService CreateService(ListSchema schema, FakeRowSource source, Web.LocaleResources? texts = null) => new(
        new FakeSchemaProvider(schema),
        source,
        texts ?? TestData.Texts,
        Options.Create(new ImportExportOptions()),
        new FakeTimeProvider(_now),
        NullLogger<ListExportService>.Instance);

    private static ListSchema WithSyncMax(int max) => TestData.MaterialList with { Export = new ExportOptions { Enabled = true, SyncMaxRows = max } };
}
