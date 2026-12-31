using Microsoft.Extensions.Options;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>v2 渲染（BE-323）：各组件能渲染成 PDF，二维码内容无法编码时报出记录与元素；设置环境变量 <c>MES_PRINT_PREVIEW_DIR</c> 会把页面 PNG 写到该目录供目视核对。</summary>
public sealed class PrintPdfRendererV2Tests
{
    private static readonly PrintPdfRendererV2 _renderer = new(Options.Create(new PrintOptions()));

    private static PrintRecord Record(string code = "M-0001") => new(
        Guid.CreateVersion7(),
        new Dictionary<string, string?> { ["code"] = code, ["name"] = "电机安装支架", ["qty"] = "1234567.5", ["date"] = "2026-12-31", ["created"] = "2026-12-31T08:05:09+08:00" })
    {
        Related = new Dictionary<string, string?> { ["materialId.name"] = "镀锌板" },
    };

    private static PrintPaperV2 A4() => new() { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 };

    /// <summary>覆盖七种组件里除动态列表以外的全部：文本（含格式、样式）、二维码、线条（斜线 / 虚线）、矩形、静态表格、图片、页眉页脚。</summary>
    private static PrintLayoutV2 FullLayout() => new()
    {
        Paper = A4() with { Background = "#FFFFFF" },
        Header = new PrintHeaderFooter { HeightMm = 15, Left = "编码 {{code}}", Center = "标题", Right = "{{sys.date}}", BorderWidth = 0.5, Background = "#F5F5F5", Bold = true },
        Footer = new PrintHeaderFooter { HeightMm = 12, Center = "第 {{sys.page}} / {{sys.pages}} 页", BorderWidth = 0.5 },
        Elements =
        [
            new PrintElementV2 { Id = "t1", Type = PrintElementTypesV2.Text, X = 15, Y = 35, Width = 80, Height = 8, Content = "名称：{{name}}（{{materialId.name}}）", FontSize = 14, Bold = true, Underline = true, Color = "#1D4ED8" },
            new PrintElementV2 { Id = "t2", Type = PrintElementTypesV2.Text, X = 15, Y = 45, Width = 80, Height = 8, Content = "{{qty}}", Format = PrintFormats.Number, Thousands = true, Align = PrintAligns.Right },
            new PrintElementV2 { Id = "t3", Type = PrintElementTypesV2.Text, X = 15, Y = 55, Width = 80, Height = 8, Content = "{{qty}}", Format = PrintFormats.Number, Uppercase = true },
            new PrintElementV2 { Id = "t4", Type = PrintElementTypesV2.Text, X = 15, Y = 65, Width = 80, Height = 8, Content = "{{created}}", Format = PrintFormats.Date, DateForm = "yyyy年MM月dd日" },
            new PrintElementV2 { Id = "q1", Type = PrintElementTypesV2.QrCode, X = 120, Y = 35, Width = 30, Height = 30, Content = "{{code}}" },
            new PrintElementV2 { Id = "q2", Type = PrintElementTypesV2.Text, X = 160, Y = 35, Width = 30, Height = 30, Content = "{{code}}", AsQr = true },
            new PrintElementV2 { Id = "l1", Type = PrintElementTypesV2.Line, X1 = 15, Y1 = 80, X2 = 195, Y2 = 80, BorderWidth = 0.4, BorderColor = "#000000" },
            new PrintElementV2 { Id = "l2", Type = PrintElementTypesV2.Line, X1 = 15, Y1 = 85, X2 = 195, Y2 = 100, BorderWidth = 0.6, BorderColor = "#DC2626", LineStyle = PrintLineStyles.Dashed },
            new PrintElementV2 { Id = "l3", Type = PrintElementTypesV2.Line, X1 = 105, Y1 = 105, X2 = 105, Y2 = 125, LineStyle = PrintLineStyles.Dotted },
            new PrintElementV2 { Id = "r1", Type = PrintElementTypesV2.Rect, X = 15, Y = 105, Width = 80, Height = 20, BorderWidth = 0.5, BorderColor = "#16A34A", Fill = "#DCFCE7", Radius = 3 },
            new PrintElementV2
            {
                Id = "s1", Type = PrintElementTypesV2.StaticTable, X = 15, Y = 135, Width = 120, Height = 40, Rows = 2, Cols = 3,
                RowHeights = [20, 20], ColWidths = [40, 40, 40],
                Cells =
                [
                    [new PrintCell { Content = "物料" }, new PrintCell { Content = "{{code}}", Bold = true }, new PrintCell { Content = "{{code}}", Format = PrintFormats.QrCode, Align = PrintAligns.Center }],
                    [new PrintCell { Content = "数量" }, new PrintCell { Content = "{{qty}}", Format = PrintFormats.Number, Thousands = true, Align = PrintAligns.Right }, new PrintCell { Content = "{{date}}", Format = PrintFormats.Date, DateForm = "yyyy/MM/dd" }],
                ],
            },
            new PrintElementV2 { Id = "i1", Type = PrintElementTypesV2.Image, X = 150, Y = 135, Width = 40, Height = 30, Source = PrintImageSources.Upload, AttachmentId = Guid.CreateVersion7(), Opacity = 60 },
        ],
    };

    private static PrintRenderContext Context() => new()
    {
        SystemValues = new Dictionary<string, string?> { ["sys.date"] = "2026-12-31" },
        Images = new Dictionary<string, byte[]> { [PrintRenderContext.ImageKey(0, "i1")] = SamplePng() },
    };

    [Fact]
    public void Render_AllComponents_ProducesPdf_OnePagePerRecord()
    {
        var records = new[] { Record("M-0001"), Record("M-0002"), Record("M-0003") };

        var pdf = _renderer.Render(FullLayout(), records, Context());

        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
        _renderer.RenderImages(FullLayout(), records, Context()).Count.ShouldBe(3);
    }

    [Fact]
    public void Render_WritesPreviewImages_WhenRequested()
    {
        if (Environment.GetEnvironmentVariable("MES_PRINT_PREVIEW_DIR") is not { Length: > 0 } directory)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var images = _renderer.RenderImages(FullLayout(), [Record()], Context());
        File.WriteAllBytes(Path.Combine(directory, "v2-all-components.png"), images[0]);
    }

    [Fact]
    public void Render_LabelPaperWithMargins_Works()
    {
        var layout = new PrintLayoutV2
        {
            Paper = new PrintPaperV2 { Size = PrintPaperPresets.Label60x40, WidthMm = 60, HeightMm = 40, Margin = new PrintMargin(2, 2, 2, 2) },
            Elements =
            [
                new PrintElementV2 { Id = "qr", Type = PrintElementTypesV2.QrCode, X = 2, Y = 6, Width = 26, Height = 26, Content = "{{code}}" },
                new PrintElementV2 { Id = "c", Type = PrintElementTypesV2.Text, X = 30, Y = 2, Width = 28, Height = 5, Content = "{{code}}", FontSize = 9 },
            ],
        };

        _renderer.RenderImages(layout, [Record(), Record("M-2")]).Count.ShouldBe(2);
    }

    [Fact]
    public void Render_EmptyQrContent_ThrowsWithRecordAndElement()
    {
        var layout = new PrintLayoutV2
        {
            Paper = A4(),
            Elements = [new PrintElementV2 { Id = "qr", Type = PrintElementTypesV2.QrCode, X = 10, Y = 10, Width = 20, Height = 20, Content = "{{missing}}" }],
        };

        var exception = Should.Throw<PrintRenderException>(() => _renderer.Render(layout, [Record(), Record()]));

        exception.RecordIndex.ShouldBe(0);
        exception.ElementId.ShouldBe("qr");
    }

    [Fact]
    public void Render_ImageWithoutFile_IsSkippedWithoutError()
    {
        var layout = new PrintLayoutV2
        {
            Paper = A4(),
            Elements = [new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, X = 10, Y = 10, Width = 20, Height = 20, Source = PrintImageSources.Field, Field = "photo" }],
        };

        _renderer.Render(layout, [Record()]).Length.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Render_NoRecords_Throws() => Should.Throw<ArgumentException>(() => _renderer.Render(FullLayout(), []));

    /// <summary>一张 2×2 的 PNG，用来验证图片与透明度分支。</summary>
    private static byte[] SamplePng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8z8Dwn4EIwESMolGF5CsEAGSaAxD9QJ2pAAAAAElFTkSuQmCC");
}
