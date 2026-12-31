using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Extensions.Options;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>
/// QA-320：画布与 PDF 一致性（版面里的毫米坐标渲染后落在对应像素位置）、旧模板升级后可渲染、批量与大明细的耗时上限。
/// 耗时上限取宽松值（只拦截数量级退化，不做精确基线）。
/// </summary>
public sealed class PrintConsistencyAndPerformanceTests
{
    private const int Dpi = 150;

    private static readonly PrintPdfRendererV2 _renderer = new(Options.Create(new PrintOptions()));

    private static int Px(double mm) => (int)Math.Round(mm / 25.4 * Dpi);

    private static PrintPaperV2 Paper(double width, double height, string size = PrintPaperPresets.A4) =>
        new() { Size = size, WidthMm = width, HeightMm = height };

    private static PrintElementV2 Rect(string id, double x, double y, double width, double height, string fill) =>
        new() { Id = id, Type = PrintElementTypesV2.Rect, X = x, Y = y, Width = width, Height = height, Fill = fill, BorderWidth = 0 };

    /// <summary>颜色在容差内相等（背景色经 PDF 色彩转换后会有几级偏差）。</summary>
    private static void Near((int R, int G, int B) actual, int r, int g, int b)
    {
        Math.Abs(actual.R - r).ShouldBeLessThanOrEqualTo(20, $"实际 {actual}");
        Math.Abs(actual.G - g).ShouldBeLessThanOrEqualTo(20, $"实际 {actual}");
        Math.Abs(actual.B - b).ShouldBeLessThanOrEqualTo(20, $"实际 {actual}");
    }

    private static PrintRecord Record() => new(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = "WO-1" });

    [Theory]
    [InlineData(210, 297)]
    [InlineData(297, 210)]
    [InlineData(60, 40)]
    public void PageSize_MatchesPaperInMillimetres(double width, double height)
    {
        var layout = new PrintLayoutV2 { Paper = Paper(width, height, PrintPaperPresets.Custom), Elements = [] };

        var image = Png.Decode(_renderer.RenderImages(layout, [Record()])[0]);

        image.Width.ShouldBeInRange(Px(width) - 1, Px(width) + 1);
        image.Height.ShouldBeInRange(Px(height) - 1, Px(height) + 1);
    }

    [Fact]
    public void Rects_LandOnTheirMillimetreCoordinates()
    {
        // 四角各一块不同颜色的矩形，另有一块在中间；画布上的位置换算成像素后，渲染结果在该处必须是对应颜色，在外面必须是白色
        var layout = new PrintLayoutV2
        {
            Paper = Paper(210, 297),
            Elements =
            [
                Rect("tl", 10, 10, 30, 20, "#FF0000"),
                Rect("tr", 170, 10, 30, 20, "#00FF00"),
                Rect("bl", 10, 267, 30, 20, "#0000FF"),
                Rect("mid", 90, 140, 30, 20, "#000000"),
            ],
        };

        var image = Png.Decode(_renderer.RenderImages(layout, [Record()])[0]);

        Near(image.At(Px(25), Px(20)), 255, 0, 0);
        Near(image.At(Px(185), Px(20)), 0, 255, 0);
        Near(image.At(Px(25), Px(277)), 0, 0, 255);
        Near(image.At(Px(105), Px(150)), 0, 0, 0);
        // 边界两侧各 1.5 mm：里面是色块，外面是白纸
        Near(image.At(Px(10) + 3, Px(20)), 255, 0, 0);
        Near(image.At(Px(10) - 3, Px(20)), 255, 255, 255);
        Near(image.At(Px(25), Px(10) + 3), 255, 0, 0);
        Near(image.At(Px(25), Px(10) - 3), 255, 255, 255);
        Near(image.At(Px(25), Px(30) + 3), 255, 255, 255);
        Near(image.At(Px(150), Px(100)), 255, 255, 255);
    }

    [Fact]
    public void HeaderAndFooter_ReserveSpaceAndStayPinned()
    {
        // 页眉 20 mm、页脚 15 mm 填充背景色，位于默认 10 mm 页边距之内（页眉 10–30，页脚 272–287）；正文元素的坐标仍以纸张左上角为原点
        var layout = new PrintLayoutV2
        {
            Paper = Paper(210, 297),
            Header = new PrintHeaderFooter { HeightMm = 20, Background = "#FF0000" },
            Footer = new PrintHeaderFooter { HeightMm = 15, Background = "#0000FF" },
            Elements = [Rect("body", 50, 100, 20, 20, "#00FF00")],
        };

        var image = Png.Decode(_renderer.RenderImages(layout, [Record()])[0]);

        Near(image.At(Px(105), Px(20)), 255, 0, 0);
        Near(image.At(Px(105), Px(5)), 255, 255, 255);
        Near(image.At(Px(105), Px(280)), 0, 0, 255);
        Near(image.At(Px(105), Px(292)), 255, 255, 255);
        Near(image.At(Px(60), Px(110)), 0, 255, 0);
        Near(image.At(Px(105), Px(150)), 255, 255, 255);
    }

    [Fact]
    public void UpgradedLegacyTemplate_RendersWithElementsAtTheOldPositions()
    {
        // 旧版模板：A4 纵向、边距 10 mm、页眉 22 mm；正文区矩形（相对正文区左上角 20, 5）升级后应落在纸张坐标 (30, 10 + 22 + 5)
        var v1 = new PrintLayout
        {
            Paper = new PrintPaper { Size = PrintPaperSizes.A4, MarginMm = 10, HeaderHeightMm = 22, FooterHeightMm = 8 },
            Elements =
            [
                new PrintElement { Id = "box", Type = PrintElementTypes.Line, Band = PrintBands.Body, X = 20, Y = 5, Width = 30, Height = 20, Shape = "rect", Text = string.Empty },
            ],
        };
        var upgraded = PrintLayoutUpgrader.Upgrade(v1);
        upgraded.Succeeded.ShouldBeTrue();
        var layout = upgraded.Layout!;
        layout = layout with { Elements = [layout.Elements.Single() with { Fill = "#FF0000", BorderWidth = 0 }] };
        var box = layout.Elements.Single();

        (box.X, box.Y).ShouldBe((30d, 37d));
        var image = Png.Decode(_renderer.RenderImages(layout, [Record()])[0]);

        Near(image.At(Px(45), Px(47)), 255, 0, 0);
        Near(image.At(Px(45), Px(34)), 255, 255, 255);
    }

    [Fact]
    public void Batch_200RecordsOnOneTemplate_FinishesInReasonableTime()
    {
        var layout = new PrintLayoutV2
        {
            Paper = Paper(60, 40, PrintPaperPresets.Custom),
            Elements =
            [
                new PrintElementV2 { Id = "qr", Type = PrintElementTypesV2.QrCode, X = 2, Y = 6, Width = 26, Height = 26, Content = "{{code}}" },
                new PrintElementV2 { Id = "c", Type = PrintElementTypesV2.Text, X = 30, Y = 2, Width = 28, Height = 5, Content = "{{code}}", FontSize = 9 },
            ],
        };
        var records = Enumerable.Range(0, 200)
            .Select(index => new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = $"M-{index:D5}" }))
            .ToList();
        _ = _renderer.Render(layout, records.Take(2).ToList());

        var watch = Stopwatch.StartNew();
        var pdf = _renderer.Render(layout, records);
        watch.Stop();

        pdf.Length.ShouldBeGreaterThan(0);
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void LargeDetail_3000Rows_PaginatesAndFinishesInReasonableTime()
    {
        var rows = Enumerable.Range(1, 3000)
            .Select(index => (IReadOnlyDictionary<string, string?>)new Dictionary<string, string?> { ["name"] = $"零件 {index}", ["qty"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .ToList();
        var record = new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = "WO-1" })
        {
            Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> { ["lines"] = rows },
        };
        var layout = new PrintLayoutV2
        {
            Paper = Paper(210, 297),
            Footer = new PrintHeaderFooter { HeightMm = 8, Center = "第 {{sys.page}} / {{sys.pages}} 页" },
            Elements =
            [
                new PrintElementV2
                {
                    Id = "d", Type = PrintElementTypesV2.DynamicTable, X = 10, Y = 20, Width = 190, Height = 20, DataSource = "lines", ShowHeader = true, ShowIndex = true, RowHeight = 8,
                    Columns =
                    [
                        new PrintColumn { Title = "名称", Content = "{{name}}", Width = 100 },
                        new PrintColumn { Title = "数量", Content = "{{qty}}", Format = PrintFormats.Number, Decimals = 0, Total = true },
                    ],
                },
            ],
        };

        var watch = Stopwatch.StartNew();
        var pages = _renderer.RenderImages(layout, [record]);
        watch.Stop();

        pages.Count.ShouldBeGreaterThan(50);
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromMinutes(2));
    }

    /// <summary>够用的 PNG 解码器（8 位 RGB / RGBA、非隔行），只为在测试里取像素颜色，避免引入图形库。</summary>
    private sealed class Png
    {
        private readonly byte[] _pixels;
        private readonly int _bytesPerPixel;

        private Png(int width, int height, int bytesPerPixel, byte[] pixels)
        {
            Width = width;
            Height = height;
            _bytesPerPixel = bytesPerPixel;
            _pixels = pixels;
        }

        public int Width { get; }

        public int Height { get; }

        public (int R, int G, int B) At(int x, int y)
        {
            var offset = ((y * Width) + x) * _bytesPerPixel;
            return (_pixels[offset], _pixels[offset + 1], _pixels[offset + 2]);
        }

        public static Png Decode(byte[] data)
        {
            int width = 0, height = 0, channels = 0;
            using var compressed = new MemoryStream();
            var position = 8;
            while (position < data.Length)
            {
                var length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position));
                var type = System.Text.Encoding.ASCII.GetString(data, position + 4, 4);
                var body = data.AsSpan(position + 8, length);
                switch (type)
                {
                    case "IHDR":
                        width = BinaryPrimitives.ReadInt32BigEndian(body);
                        height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                        body[8].ShouldBe((byte)8);
                        body[12].ShouldBe((byte)0);
                        channels = body[9] switch { 2 => 3, 6 => 4, _ => throw new NotSupportedException($"PNG 颜色类型 {body[9]}") };
                        break;
                    case "IDAT":
                        compressed.Write(body);
                        break;
                }

                position += 12 + length;
            }

            compressed.Position = 0;
            using var inflate = new ZLibStream(compressed, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            inflate.CopyTo(raw);
            var source = raw.ToArray();

            var stride = width * channels;
            var pixels = new byte[stride * height];
            for (var row = 0; row < height; row++)
            {
                var filter = source[row * (stride + 1)];
                for (var column = 0; column < stride; column++)
                {
                    var value = source[(row * (stride + 1)) + 1 + column];
                    var left = column >= channels ? pixels[(row * stride) + column - channels] : 0;
                    var up = row > 0 ? pixels[((row - 1) * stride) + column] : 0;
                    var upLeft = row > 0 && column >= channels ? pixels[((row - 1) * stride) + column - channels] : 0;
                    pixels[(row * stride) + column] = (byte)(value + filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, upLeft),
                        _ => throw new NotSupportedException($"PNG 过滤类型 {filter}"),
                    });
                }
            }

            return new Png(width, height, channels, pixels);
        }

        private static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }
}
