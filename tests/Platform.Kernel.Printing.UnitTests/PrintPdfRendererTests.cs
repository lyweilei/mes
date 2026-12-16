using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Platform.Kernel.Printing.UnitTests;

public sealed partial class PrintPdfRendererTests
{
    private static PrintPdfRenderer Renderer() => new(Options.Create(new PrintOptions()));

    private static PrintLayout Label() => new()
    {
        Paper = new PrintPaper { Size = PrintPaperSizes.Custom, WidthMm = 60, HeightMm = 40, MarginMm = 2 },
        Elements =
        [
            new PrintElement { Id = "t1", Type = PrintElementTypes.Text, Band = PrintBands.Body, X = 0, Y = 0, Width = 40, Text = "物料：{{name}}", Bold = true },
            new PrintElement { Id = "f1", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 0, Y = 6, Width = 40, Label = "编码：", FieldKey = "code" },
            new PrintElement { Id = "q1", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 40, Y = 0, Width = 16, Height = 16, BarcodeFormat = PrintBarcodeFormats.QrCode, Text = "{{code}}" },
            new PrintElement { Id = "b1", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 20, Width = 50, Height = 12, BarcodeFormat = PrintBarcodeFormats.Code128, Text = "{{code}}", ShowText = true },
        ],
    };

    private static PrintRecord Record(string code = "MAT-0001") =>
        new(Guid.CreateVersion7(), new Dictionary<string, string?> { ["name"] = "六角螺栓 M8", ["code"] = code });

    private static int Pages(byte[] pdf) => PageObject().Count(Encoding.Latin1.GetString(pdf));

    [Fact]
    public void Render_Label_WritesOnePagePerRecord()
    {
        var pdf = Renderer().Render(Label(), [Record(), Record("MAT-0002"), Record("MAT-0003")]);

        Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
        Pages(pdf).ShouldBe(3);
    }

    [Fact]
    public void Render_SamePage_SizeFollowsPaper()
    {
        // 标签纸 60 × 40 mm = 170.08 × 113.39 pt
        var text = Encoding.Latin1.GetString(Renderer().Render(Label(), [Record()]));
        var box = MediaBox().Match(text);

        box.Success.ShouldBeTrue();
        double.Parse(box.Groups["w"].Value, CultureInfo.InvariantCulture).ShouldBe(170.08, 0.5);
        double.Parse(box.Groups["h"].Value, CultureInfo.InvariantCulture).ShouldBe(113.39, 0.5);
    }

    [Fact]
    public void Render_TableOverflow_SpansPagesAndKeepsBandsOnEveryPage()
    {
        var layout = new PrintLayout
        {
            Paper = new PrintPaper { Size = PrintPaperSizes.A4, MarginMm = 10, HeaderHeightMm = 20, FooterHeightMm = 10 },
            Elements =
            [
                new PrintElement { Id = "h1", Type = PrintElementTypes.Text, Band = PrintBands.Header, X = 0, Y = 2, Width = 100, Text = "工艺路线卡 {{code}}", FontSize = 16, Bold = true },
                new PrintElement { Id = "f1", Type = PrintElementTypes.Text, Band = PrintBands.Footer, X = 0, Y = 2, Width = 190, Text = "第 {{page}} / {{pages}} 页", Align = PrintAligns.Right },
                new PrintElement
                {
                    Id = "t1", Type = PrintElementTypes.Table, Band = PrintBands.Body, X = 0, Y = 12, Width = 190, DetailKey = "lines",
                    Columns =
                    [
                        new PrintTableColumn { Title = "序号", FieldKey = "no", Width = 20 },
                        new PrintTableColumn { Title = "工序", FieldKey = "process" },
                        new PrintTableColumn { Title = "数量", FieldKey = "qty", Width = 30, Align = PrintAligns.Right },
                    ],
                },
            ],
        };
        var rows = Enumerable.Range(1, 70)
            .Select(n => (IReadOnlyDictionary<string, string?>)new Dictionary<string, string?> { ["no"] = n.ToString(CultureInfo.InvariantCulture), ["process"] = "车削 " + n, ["qty"] = "1.000000" })
            .ToList();
        var record = new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = "RT-001" })
        {
            Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> { ["lines"] = rows },
        };

        var pdf = Renderer().Render(layout, [record, record]);

        // 70 行在 A4 上占 3 页，两条记录共 6 页；页码按单据计（每条记录各自从第 1 页起）
        Pages(pdf).ShouldBe(6);
    }

    [Fact]
    public void Render_BarcodeContentEmpty_ReportsRecordAndElement()
    {
        var exception = Should.Throw<PrintRenderException>(() => Renderer().Render(Label(), [Record(), Record(code: "")]));

        exception.RecordIndex.ShouldBe(1);
        exception.ElementId.ShouldBe("q1");
    }

    [Fact]
    public void Render_Code128WithChinese_Fails_ButQrCodeAcceptsIt()
    {
        var chinese = Record("物料-1");
        var oneD = Label() with { Elements = [.. Label().Elements.Where(item => item.Id == "b1")] };
        var qr = Label() with { Elements = [.. Label().Elements.Where(item => item.Id == "q1")] };

        Should.Throw<PrintRenderException>(() => Renderer().Render(oneD, [chinese]));
        Pages(Renderer().Render(qr, [chinese])).ShouldBe(1);
    }

    [Fact]
    public void Render_ShortTableWithFixedElementBelow_Renders()
    {
        var layout = new PrintLayout
        {
            Paper = new PrintPaper { Size = PrintPaperSizes.A4, MarginMm = 10 },
            Elements =
            [
                new PrintElement { Id = "t1", Type = PrintElementTypes.Table, Band = PrintBands.Body, X = 0, Y = 0, Width = 190, DetailKey = "lines", Columns = [new PrintTableColumn { Title = "No", FieldKey = "no" }] },
                new PrintElement { Id = "s1", Type = PrintElementTypes.Text, Band = PrintBands.Body, X = 0, Y = 200, Width = 60, Text = "Signature" },
            ],
        };
        var record = Record() with { Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> { ["lines"] = [new Dictionary<string, string?> { ["no"] = "1" }] } };

        Pages(Renderer().Render(layout, [record])).ShouldBe(1);
    }

    [Fact]
    public void Render_Image_Embeds()
    {
        const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        var layout = Label() with
        {
            Elements = [new PrintElement { Id = "i", Type = PrintElementTypes.Image, Band = PrintBands.Body, X = 0, Y = 0, Width = 10, Height = 10, ImageData = "data:image/png;base64," + Pixel }],
        };

        Pages(Renderer().Render(layout, [Record()])).ShouldBe(1);
    }

    [Fact]
    public async Task Render_FromThreadPool_DoesNotDeadlock()
    {
        var renderer = Renderer();

        // 服务里把渲染放到线程池执行（不占请求线程）；并发的几次渲染都要能完成
        var pdfs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => renderer.Render(Label(), [Record()]))));

        pdfs.ShouldAllBe(pdf => pdf.Length > 500);
    }

    [Fact]
    public void Render_NoRecords_Throws() =>
        Should.Throw<ArgumentException>(() => Renderer().Render(Label(), []));

    [GeneratedRegex("/Type\\s*/Page\\b(?!s)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PageObject();

    [GeneratedRegex("/MediaBox\\s*\\[\\s*0\\s+0\\s+(?<w>[0-9.]+)\\s+(?<h>[0-9.]+)\\s*\\]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MediaBox();
}
