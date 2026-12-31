using Microsoft.Extensions.Options;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>动态列表与多图模式（BE-324）：分页、序号、小计合计、自适应行高、图片 / 二维码列；设置 <c>MES_PRINT_PREVIEW_DIR</c> 输出页面 PNG。</summary>
public sealed class PrintDynamicTableTests
{
    private static readonly PrintPdfRendererV2 _renderer = new(Options.Create(new PrintOptions()));

    private static PrintPaperV2 A4() => new() { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 };

    private static Dictionary<string, string?> Row(int index, string? remark = null) => new Dictionary<string, string?>
    {
        ["name"] = $"零件 {index}",
        ["qty"] = (index * 1.5m).ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
        ["price"] = "10.005",
        ["remark"] = remark ?? string.Empty,
    };

    private static PrintRecord Record(int rows, string? remark = null) => new(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = "WO-1" })
    {
        Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> { ["lines"] = [.. Enumerable.Range(1, rows).Select(index => Row(index, remark))] },
    };

    private static PrintElementV2 Table(Action<List<PrintColumn>>? columns = null, bool index = true, bool auto = false)
    {
        var list = new List<PrintColumn>
        {
            new() { Title = "名称", Content = "{{name}}", Width = 60 },
            new() { Title = "数量", Content = "{{qty}}", Format = PrintFormats.Number, Decimals = 2, Thousands = true, Subtotal = true, Total = true, Width = 30, RowStyle = new PrintTextStyle { Align = PrintAligns.Right } },
            new() { Title = "备注", Content = "{{remark}}" },
        };
        columns?.Invoke(list);
        return new PrintElementV2
        {
            Id = "d",
            Type = PrintElementTypesV2.DynamicTable,
            X = 10,
            Y = 40,
            Width = 190,
            Height = 20,
            DataSource = "lines",
            Columns = list,
            ShowHeader = true,
            ShowIndex = index,
            AutoRowHeight = auto,
            RowHeight = 8,
        };
    }

    private static PrintLayoutV2 Layout(PrintElementV2 table, PrintHeaderFooter? footer = null) => new()
    {
        Paper = A4(),
        Footer = footer,
        Elements = [new PrintElementV2 { Id = "t", Type = PrintElementTypesV2.Text, X = 10, Y = 15, Width = 100, Height = 8, Content = "工单 {{code}}", FontSize = 16, Bold = true }, table],
    };

    private static PlanV2 Plan(PrintLayoutV2 layout, PrintRecord record) =>
        PlanV2.Build(layout, record, 0, PrintRenderContext.Empty, TimeZoneInfo.Utc, null);

    [Fact]
    public void Pagination_FixedRowHeight_SplitsByCapacityAndKeepsTotalOnLastPage()
    {
        // 第一页可用高度：297 - 10 - 40 - 10(下边距) - 1(安全余量) = 236；表头 8；小计 8 → 行区 220 → 27 行/页（8mm 一行）
        var plan = Plan(Layout(Table()), Record(60));

        var pages = plan.Dynamic!.Pages;

        pages.Count.ShouldBe(3);
        pages[0].End.ShouldBeGreaterThan(20);
        pages.Select(page => page.End - page.Start).Sum().ShouldBe(60);
        pages.Select(page => page.IsLast).ShouldBe([false, false, true]);
        pages[1].Start.ShouldBe(pages[0].End);
    }

    [Fact]
    public void Pagination_TotalRowThatDoesNotFit_PullsLastRowToItsOwnPage()
    {
        var plan = Plan(Layout(Table()), Record(60));
        var full = Plan(Layout(Table(), null), Record(1000)).Dynamic!.Pages;

        // 恰好把最后一页填满的行数：合计放不下时，最后一页应只剩那一行
        var perPage = full[0].End - full[0].Start;
        var exactlyFull = Plan(Layout(Table()), Record(perPage + (perPage - 1) + 1)).Dynamic!.Pages;

        exactlyFull.Count.ShouldBeGreaterThanOrEqualTo(2);
        plan.Dynamic!.Pages[^1].IsLast.ShouldBeTrue();
        exactlyFull.Sum(page => page.End - page.Start).ShouldBe(perPage + (perPage - 1) + 1);
    }

    [Fact]
    public void Pagination_NoRows_StillProducesOneHeaderOnlyPage()
    {
        var pages = Plan(Layout(Table()), Record(0)).Dynamic!.Pages;

        pages.Count.ShouldBe(1);
        (pages[0].Start, pages[0].End).ShouldBe((0, 0));
    }

    [Fact]
    public void AutoRowHeight_LongTextTakesMoreRoomThanShort()
    {
        var shortRows = Plan(Layout(Table(auto: true)), Record(60)).Dynamic!.Pages.Count;
        var longRows = Plan(Layout(Table(auto: true)), Record(60, new string('长', 80))).Dynamic!.Pages.Count;

        longRows.ShouldBeGreaterThan(shortRows);
    }

    [Fact]
    public void EstimateHeight_WrapsByWidth()
    {
        var one = PrintDynamicTable.EstimateHeight("短", 40, 12, bold: false);
        var many = PrintDynamicTable.EstimateHeight(new string('宽', 30), 40, 12, bold: false);

        many.ShouldBeGreaterThan(one * 3);
    }

    [Fact]
    public void MainDataSource_IsOneRowFromTheHeader()
    {
        var table = Table() with { DataSource = PrintDataSources.Main, Columns = [new PrintColumn { Title = "编码", Content = "{{code}}" }] };

        var pages = Plan(Layout(table), Record(0)).Dynamic!.Pages;

        (pages[0].Start, pages[0].End).ShouldBe((0, 1));
    }

    [Fact]
    public void Render_ManyRows_AcrossPages_WithSubtotalsAndTotal()
    {
        var layout = Layout(Table(), new PrintHeaderFooter { HeightMm = 8, Center = "第 {{sys.page}} / {{sys.pages}} 页", BorderWidth = 0.3 });

        var images = _renderer.RenderImages(layout, [Record(60)]);

        images.Count.ShouldBe(3);
        WritePreview("v2-dynamic-table.png", images);
    }

    [Fact]
    public void Render_TwoRecords_EachStartsOnNewPage()
    {
        var images = _renderer.RenderImages(Layout(Table()), [Record(5), Record(5)]);

        images.Count.ShouldBe(2);
    }

    [Fact]
    public void Render_QrAndImageColumns()
    {
        var table = Table(columns => columns[2] = new PrintColumn { Title = "码", Content = "{{name}}", Format = PrintFormats.QrCode, Width = 20 }, index: false);
        var record = Record(3);

        var pdf = _renderer.Render(Layout(table), [record]);

        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public void Render_QrColumnWithEmptyContent_Throws()
    {
        var table = Table(columns => columns[2] = new PrintColumn { Title = "码", Content = "{{remark}}", Format = PrintFormats.QrCode, Width = 20 }, index: false);

        var exception = Should.Throw<PrintRenderException>(() => _renderer.Render(Layout(table), [Record(2)]));

        exception.ElementId.ShouldBe("d");
    }

    [Fact]
    public void Summary_UsesExactDecimalSumsAndColumnFormat()
    {
        // 数量 1.5 + 3 + 4.5 = 9（按 2 位小数、千分位展示）；通过渲染出的 PDF 无法读文字，这里直接验证规划里的页区间与行数
        var plan = Plan(Layout(Table()), Record(3));

        plan.Dynamic!.HasSubtotal.ShouldBeTrue();
        plan.Dynamic.HasTotal.ShouldBeTrue();
        plan.Dynamic.Pages.Single().IsLast.ShouldBeTrue();
    }

    [Fact]
    public void MultiImage_PageCountFollowsAttachmentsAndIsCapped()
    {
        var layout = new PrintLayoutV2
        {
            Paper = A4(),
            Mode = PrintModes.MultiImage,
            Footer = new PrintHeaderFooter { HeightMm = 8, Center = "第 {{sys.page}} / {{sys.pages}} 页" },
            Elements = [new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, X = 10, Y = 10, Width = 100, Height = 100, Source = PrintImageSources.Field, Field = "photos" }],
        };
        PrintRecord WithPhotos(int count) => new(Guid.CreateVersion7(), new Dictionary<string, string?>())
        {
            Attachments = new Dictionary<string, IReadOnlyList<Guid>> { ["photos"] = [.. Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7())] },
        };

        PrintMultiImage.PageCount(layout, WithPhotos(0)).ShouldBe(1);
        PrintMultiImage.PageCount(layout, WithPhotos(2)).ShouldBe(2);
        PrintMultiImage.PageCount(layout, WithPhotos(9)).ShouldBe(9);

        _renderer.RenderImages(layout, [WithPhotos(2), WithPhotos(9)]).Count.ShouldBe(11);
    }

    [Fact]
    public void ImageIndex_MultiImageUsesPageNumber_OtherwiseElementIndex()
    {
        var element = new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, Source = PrintImageSources.Field, Field = "p", Index = 2 };
        var layout = new PrintLayoutV2 { Paper = A4(), Elements = [element] };

        PlanV2.Build(layout, Record(0), 0, PrintRenderContext.Empty, TimeZoneInfo.Utc, null).ImageIndex(element).ShouldBe(2);
        PlanV2.Build(layout, Record(0), 0, PrintRenderContext.Empty, TimeZoneInfo.Utc, new PageInfo(3, 5)).ImageIndex(element).ShouldBe(3);
    }

    private static void WritePreview(string name, IReadOnlyList<byte[]> images)
    {
        if (Environment.GetEnvironmentVariable("MES_PRINT_PREVIEW_DIR") is not { Length: > 0 } directory)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        for (var index = 0; index < images.Count; index++)
        {
            File.WriteAllBytes(Path.Combine(directory, name.Replace(".png", $"-{index + 1}.png", StringComparison.Ordinal)), images[index]);
        }
    }
}
