using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Platform.Kernel.Printing;

/// <summary>渲染 v2 版面时由调用方准备的内核数据：系统变量与已取好的图片文件。</summary>
internal sealed record PrintRenderContext
{
    public static PrintRenderContext Empty { get; } = new();

    /// <summary>系统变量（<c>sys.date</c>、<c>sys.user</c>、<c>sys.factory.*</c>），页码由渲染器处理。</summary>
    public IReadOnlyDictionary<string, string?> SystemValues { get; init; } = new Dictionary<string, string?>();

    /// <summary>图片元素的文件，键见 <see cref="ImageKey"/>；没有的元素不印图。</summary>
    public IReadOnlyDictionary<string, byte[]> Images { get; init; } = new Dictionary<string, byte[]>();

    /// <summary>图片元素第 <paramref name="index"/> 张图（从 1 起）的键；上传 / 地址来源只有第 1 张。</summary>
    public static string ImageKey(int recordIndex, string elementId, int index = 1) => $"{recordIndex}/{elementId}/{index}";

    /// <summary>动态列表某行某列（图片列）的图片键。</summary>
    public static string CellImageKey(int recordIndex, string elementId, int row, int column) => $"{recordIndex}/{elementId}/{row}/{column}";
}

/// <summary>
/// v2 版面渲染（BE-323）：每条记录从新的一页开始；元素按纸张坐标绝对定位，画在页面前景层（不受页边距影响），
/// 「每页重复」的元素与页眉页脚每页印，其余固定元素只印第一页。动态列表见 BE-324。纯 CPU 计算；单例。
/// </summary>
internal sealed class PrintPdfRendererV2(IOptions<PrintOptions> options)
{
    private const float DefaultFontSize = 12;
    private const float TableFontSize = 14;
    private const float CellPaddingMm = 1;
    private const double DefaultLineWidthMm = 0.4;
    private const double DefaultRectWidthMm = 0.5;
    private const string DefaultBorderColor = "#333333";
    private const string LightBorderColor = "#D9D9D9";
    private const string BandBorderColor = "#E0E0E0";

    private static readonly Lock _fontLock = new();
    private static bool _fontsRegistered;

    static PrintPdfRendererV2() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>渲染。二维码内容无法编码时抛出 <see cref="PrintRenderException"/>（指明记录序号与元素）。</summary>
    public byte[] Render(PrintLayoutV2 layout, IReadOnlyList<PrintRecord> records, PrintRenderContext? context = null) =>
        BuildDocument(layout, records, context).GeneratePdf();

    /// <summary>每页渲染成 PNG（测试与排版核对用）。</summary>
    internal IReadOnlyList<byte[]> RenderImages(PrintLayoutV2 layout, IReadOnlyList<PrintRecord> records, PrintRenderContext? context = null) =>
        [.. BuildDocument(layout, records, context).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 150 })];

    private Document BuildDocument(PrintLayoutV2 layout, IReadOnlyList<PrintRecord> records, PrintRenderContext? context)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0)
        {
            throw new ArgumentException("至少需要一条记录。", nameof(records));
        }

        EnsureFonts();
        context ??= PrintRenderContext.Empty;
        var zone = ResolveZone();
        var families = options.Value.FontFamilies is { Length: > 0 } configured ? configured : new PrintOptions().FontFamilies;
        var cap = Math.Max(options.Value.MaxImagesPerRecord, 1);
        var plans = new List<PlanV2>();
        for (var index = 0; index < records.Count; index++)
        {
            var pages = layout.Mode == PrintModes.MultiImage ? PrintMultiImage.PageCount(layout, records[index], cap) : 1;
            for (var page = 1; page <= pages; page++)
            {
                plans.Add(PlanV2.Build(layout, records[index], index, context, zone, layout.Mode == PrintModes.MultiImage ? new PageInfo(page, pages) : null));
            }
        }

        var paper = layout.Paper;

        var document = Document.Create(container =>
        {
            foreach (var plan in plans)
            {
                container.Page(page =>
                {
                    page.Size(new PageSize((float)paper.WidthMm, (float)paper.HeightMm, Unit.Millimetre));
                    page.Margin(0);
                    if (paper.Background is { } background)
                    {
                        page.PageColor(background);
                    }

                    page.DefaultTextStyle(style => style.FontFamily(families).FontSize(DefaultFontSize).LineHeight(1.15f));
                    page.Foreground().Element(foreground => ComposeOverlay(foreground, plan));
                    page.Content().Section(plan.Section).Element(body => ComposeBody(body, plan));
                });
            }
        });
        return document;
    }

    /// <summary>正文区：页眉页脚之外、页边距之内。动态列表在这里分页，其余元素画在前景层。</summary>
    private static void ComposeBody(IContainer body, PlanV2 plan)
    {
        var margin = plan.Layout.Paper.Margin ?? PrintMargin.Default;
        var top = margin.Top + (plan.Layout.Header?.HeightMm ?? 0);
        var bottom = margin.Bottom + (plan.Layout.Footer?.HeightMm ?? 0);
        var padded = body.PaddingLeft((float)margin.Left, Unit.Millimetre).PaddingRight((float)margin.Right, Unit.Millimetre)
            .PaddingTop((float)top, Unit.Millimetre).PaddingBottom((float)bottom, Unit.Millimetre);
        if (plan.Dynamic is not { } table)
        {
            padded.Height((float)(plan.Layout.Paper.HeightMm - top - bottom), Unit.Millimetre);
            return;
        }

        var element = plan.DynamicElement!;
        var offset = Math.Max(0, element.Y - top);
        var left = (float)Math.Max(0, element.X - margin.Left);
        padded.Column(column =>
        {
            for (var index = 0; index < table.Pages.Count; index++)
            {
                if (index > 0)
                {
                    column.Item().PageBreak();
                }
                else if (offset > 0)
                {
                    column.Item().Height((float)offset, Unit.Millimetre);
                }

                var page = table.Pages[index];
                column.Item().PaddingLeft(left, Unit.Millimetre).Width((float)element.Width, Unit.Millimetre).Element(slot => table.Compose(slot, page));
            }
        });
    }

    private static void ComposeOverlay(IContainer overlay, PlanV2 plan)
    {
        var layout = plan.Layout;
        var margin = layout.Paper.Margin ?? PrintMargin.Default;
        var contentWidth = layout.Paper.WidthMm - margin.Left - margin.Right;
        overlay.Layers(layers =>
        {
            layers.PrimaryLayer().ExtendHorizontal().ExtendVertical();
            if (layout.Header is { } header)
            {
                layers.Layer().Element(slot => ComposeBand(slot, plan, header, margin.Left, margin.Top, contentWidth, isHeader: true));
            }

            if (layout.Footer is { } footer)
            {
                layers.Layer().Element(slot => ComposeBand(slot, plan, footer, margin.Left, layout.Paper.HeightMm - margin.Bottom - footer.HeightMm, contentWidth, isHeader: false));
            }

            foreach (var element in layout.Elements.Select((item, index) => (item, index)).OrderBy(pair => pair.item.Z).ThenBy(pair => pair.index).Select(pair => pair.item))
            {
                if (element.Type == PrintElementTypesV2.DynamicTable)
                {
                    continue;
                }

                var layer = layers.Layer();
                (element.RepeatEveryPage == true ? layer : layer.ShowOnce()).Element(slot => ComposeElement(slot, plan, element));
            }
        });
    }

    private static void ComposeBand(IContainer slot, PlanV2 plan, PrintHeaderFooter band, double x, double y, double width, bool isHeader)
    {
        var box = Place(slot, x, y, width, band.HeightMm);
        if (band.Background is { } background)
        {
            box = box.Background(background);
        }

        if (band.BorderWidth is > 0 and var borderWidth)
        {
            var color = band.BorderColor ?? BandBorderColor;
            box = isHeader
                ? box.BorderBottom((float)borderWidth, Unit.Millimetre).BorderColor(color)
                : box.BorderTop((float)borderWidth, Unit.Millimetre).BorderColor(color);
        }

        box.Row(row =>
        {
            DrawBandBlock(row.RelativeItem(), plan, band, band.Left, PrintAligns.Left);
            DrawBandBlock(row.RelativeItem(), plan, band, band.Center, PrintAligns.Center);
            DrawBandBlock(row.RelativeItem(), plan, band, band.Right, PrintAligns.Right);
        });
    }

    private static void DrawBandBlock(IContainer block, PlanV2 plan, PrintHeaderFooter band, string? template, string align)
    {
        if (string.IsNullOrEmpty(template))
        {
            return;
        }

        block.PaddingHorizontal(CellPaddingMm, Unit.Millimetre).AlignMiddle().Text(text =>
        {
            text.DefaultTextStyle(style =>
            {
                style = style.FontSize((float)(band.FontSize ?? 10));
                style = band.Bold == true ? style.Bold() : style;
                return band.Color is { } color ? style.FontColor(color) : style;
            });
            AlignText(text, align);
            AppendTemplate(text, plan, template, format: null, dateForm: null, thousands: false, uppercase: false, decimals: null);
        });
    }

    /// <summary>把元素放到纸张坐标上：左、上留白，再限定宽高。</summary>
    private static IContainer Place(IContainer slot, double x, double y, double width, double height) =>
        slot.PaddingLeft((float)x, Unit.Millimetre).PaddingTop((float)y, Unit.Millimetre)
            .Width((float)width, Unit.Millimetre).Height((float)height, Unit.Millimetre);

    private static void ComposeElement(IContainer slot, PlanV2 plan, PrintElementV2 element)
    {
        switch (element.Type)
        {
            case PrintElementTypesV2.Text:
                DrawTextElement(Place(slot, element.X, element.Y, element.Width, element.Height), plan, element);
                break;
            case PrintElementTypesV2.QrCode:
                DrawQr(Place(slot, element.X, element.Y, element.Width, element.Height), plan.Qr[element.Id], Math.Min(element.Width, element.Height), PrintAligns.Left);
                break;
            case PrintElementTypesV2.Line:
                DrawLine(slot, element);
                break;
            case PrintElementTypesV2.Rect:
                DrawRect(Place(slot, element.X, element.Y, element.Width, element.Height), element);
                break;
            case PrintElementTypesV2.Image:
                DrawImage(Place(slot, element.X, element.Y, element.Width, element.Height), plan, element);
                break;
            case PrintElementTypesV2.StaticTable:
                DrawStaticTable(Place(slot, element.X, element.Y, element.Width, element.Height), plan, element);
                break;
        }
    }

    private static void DrawTextElement(IContainer box, PlanV2 plan, PrintElementV2 element)
    {
        if (plan.Qr.TryGetValue(element.Id, out var svg))
        {
            DrawQr(box, svg, Math.Min(element.Width, element.Height), element.Align);
            return;
        }

        box.Text(text =>
        {
            text.DefaultTextStyle(style => ApplyTextStyle(style, element.FontSize, element.Bold, element.Italic, element.Underline, element.Color, DefaultFontSize));
            AlignText(text, element.Align);
            AppendTemplate(text, plan, element.Content ?? string.Empty, element.Format, element.DateForm, element.Thousands == true, element.Uppercase == true, decimals: null);
        });
    }

    internal static TextStyle ApplyTextStyle(TextStyle style, double? fontSize, bool? bold, bool? italic, bool? underline, string? color, float defaultSize)
    {
        style = style.FontSize((float)(fontSize ?? defaultSize));
        style = bold == true ? style.Bold() : style;
        style = italic == true ? style.Italic() : style;
        style = underline == true ? style.Underline() : style;
        return color is null ? style : style.FontColor(color);
    }

    internal static void AlignText(TextDescriptor text, string? align)
    {
        switch (align)
        {
            case PrintAligns.Center:
                text.AlignCenter();
                break;
            case PrintAligns.Right:
                text.AlignRight();
                break;
            default:
                text.AlignLeft();
                break;
        }
    }

    /// <summary>把含占位符的模板写进文本：页码交给 QuestPDF，其余按格式展示后原样输出。</summary>
    private static void AppendTemplate(TextDescriptor text, PlanV2 plan, string template, string? format, string? dateForm, bool thousands, bool uppercase, int? decimals)
    {
        foreach (var part in PrintText.Parse(template))
        {
            if (!part.IsKey)
            {
                text.Span(part.Text);
            }
            else if (part.Text == PrintSystemVariables.Page)
            {
                if (plan.Page is { } info)
                {
                    text.Span(info.Number.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    text.PageNumberWithinSection(plan.Section);
                }
            }
            else if (part.Text == PrintSystemVariables.Pages)
            {
                if (plan.Page is { } info)
                {
                    text.Span(info.Total.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    text.TotalPagesWithinSection(plan.Section);
                }
            }
            else
            {
                text.Span(PrintValueFormatter.Format(plan.Lookup(part.Text), format, dateForm, thousands, uppercase, decimals, plan.Zone));
            }
        }
    }

    private static void DrawQr(IContainer box, string svg, double side, string? align)
    {
        var sized = box.AlignTop();
        sized = align switch
        {
            PrintAligns.Center => sized.AlignCenter(),
            PrintAligns.Right => sized.AlignRight(),
            _ => sized.AlignLeft(),
        };
        sized.Width((float)side, Unit.Millimetre).Height((float)side, Unit.Millimetre).Svg(svg);
    }

    private static void DrawLine(IContainer slot, PrintElementV2 element)
    {
        var width = element.BorderWidth ?? DefaultLineWidthMm;
        double x1 = element.X1 ?? 0, y1 = element.Y1 ?? 0, x2 = element.X2 ?? 0, y2 = element.Y2 ?? 0;
        var left = Math.Min(x1, x2) - (width / 2);
        var top = Math.Min(y1, y2) - (width / 2);
        var boxWidth = Math.Abs(x2 - x1) + width;
        var boxHeight = Math.Abs(y2 - y1) + width;
        var svg = Svg(boxWidth, boxHeight, FormattableString.Invariant(
            $"<line x1=\"{x1 - left:0.###}\" y1=\"{y1 - top:0.###}\" x2=\"{x2 - left:0.###}\" y2=\"{y2 - top:0.###}\" {Stroke(width, element.BorderColor ?? "#000000", element.LineStyle)}/>"));
        Place(slot, Math.Max(left, 0), Math.Max(top, 0), boxWidth, boxHeight).Svg(svg);
    }

    private static void DrawRect(IContainer box, PrintElementV2 element)
    {
        var width = element.BorderWidth ?? DefaultRectWidthMm;
        var stroke = width > 0 ? Stroke(width, element.BorderColor ?? "#000000", element.LineStyle) : "stroke=\"none\"";
        var fill = element.Fill is { } color ? $"fill=\"{color}\"" : "fill=\"none\"";
        var radius = element.Radius ?? 0;
        var svg = Svg(element.Width, element.Height, FormattableString.Invariant(
            $"<rect x=\"{width / 2:0.###}\" y=\"{width / 2:0.###}\" width=\"{Math.Max(element.Width - width, 0.1):0.###}\" height=\"{Math.Max(element.Height - width, 0.1):0.###}\" rx=\"{radius:0.###}\" ry=\"{radius:0.###}\" {fill} {stroke}/>"));
        box.Svg(svg);
    }

    private static string Stroke(double width, string color, string? style)
    {
        var dash = style switch
        {
            PrintLineStyles.Dashed => FormattableString.Invariant($" stroke-dasharray=\"{width * 4:0.###} {width * 3:0.###}\""),
            PrintLineStyles.Dotted => FormattableString.Invariant($" stroke-dasharray=\"{width:0.###} {width * 2:0.###}\" stroke-linecap=\"round\""),
            _ => string.Empty,
        };
        return FormattableString.Invariant($"stroke=\"{color}\" stroke-width=\"{width:0.###}\"{dash}");
    }

    /// <summary>以毫米为单位的 SVG：viewBox 与尺寸一致，内部坐标就是毫米。</summary>
    private static string Svg(double width, double height, string inner) => FormattableString.Invariant(
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width:0.###}\" height=\"{height:0.###}\" viewBox=\"0 0 {width:0.###} {height:0.###}\">{inner}</svg>");

    private static void DrawImage(IContainer box, PlanV2 plan, PrintElementV2 element)
    {
        if (!plan.Context.Images.TryGetValue(PrintRenderContext.ImageKey(plan.RecordIndex, element.Id, plan.ImageIndex(element)), out var bytes))
        {
            return;
        }

        if (element.Opacity is { } opacity and < 100 && !IsSvg(bytes))
        {
            // QuestPDF 没有透明度接口：把图片嵌进 SVG 再设透明度
            var mime = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50]) ? "image/png" : "image/jpeg";
            var ratio = element.KeepRatio == false ? "none" : "xMidYMid meet";
            box.Svg(Svg(element.Width, element.Height, FormattableString.Invariant(
                $"<image width=\"{element.Width:0.###}\" height=\"{element.Height:0.###}\" opacity=\"{opacity / 100:0.##}\" preserveAspectRatio=\"{ratio}\" href=\"data:{mime};base64,{Convert.ToBase64String(bytes)}\"/>")));
            return;
        }

        DrawImageBytes(box, bytes, element.KeepRatio != false);
    }

    /// <summary>画图片文件（位图或 SVG）；保持比例时在框内等比缩放留白，否则拉伸填满。</summary>
    internal static void DrawImageBytes(IContainer box, byte[] bytes, bool keepRatio)
    {
        if (IsSvg(bytes))
        {
            box.Svg(Encoding.UTF8.GetString(bytes));
            return;
        }

        var image = box.Image(bytes);
        if (keepRatio)
        {
            image.FitArea();
        }
        else
        {
            image.FitUnproportionally();
        }
    }

    private static bool IsSvg(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 256)).TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith('<');

    private static void DrawStaticTable(IContainer box, PlanV2 plan, PrintElementV2 element)
    {
        var rows = element.Rows ?? 0;
        var cols = element.Cols ?? 0;
        if (rows == 0 || cols == 0 || element.RowHeights is null || element.ColWidths is null)
        {
            return;
        }

        var (borderColor, hasBorder) = element.BorderStyle switch
        {
            PrintTableBorders.None => (DefaultBorderColor, false),
            PrintTableBorders.Light => (element.BorderColor ?? LightBorderColor, true),
            _ => (element.BorderColor ?? DefaultBorderColor, true),
        };

        box.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var width in element.ColWidths)
                {
                    definition.ConstantColumn((float)width, Unit.Millimetre);
                }
            });

            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var cell = element.Cells is { } cells && r < cells.Count && c < cells[r].Count ? cells[r][c] : new PrintCell();
                    var width = element.ColWidths[c];
                    var height = element.RowHeights[r];
                    var key = $"{element.Id}/{r}/{c}";
                    table.Cell().Row((uint)(r + 1)).Column((uint)(c + 1)).Element(slot =>
                    {
                        var styled = slot.Height((float)height, Unit.Millimetre);
                        if (hasBorder)
                        {
                            styled = styled.Border(0.2f, Unit.Millimetre).BorderColor(borderColor);
                        }

                        styled = styled.Padding(CellPaddingMm, Unit.Millimetre);
                        if (plan.Qr.TryGetValue(key, out var svg))
                        {
                            DrawQr(styled, svg, Math.Min(width, height) - (2 * CellPaddingMm), cell.Align);
                            return;
                        }

                        styled.AlignMiddle().Text(text =>
                        {
                            text.DefaultTextStyle(style => ApplyTextStyle(style, cell.FontSize, cell.Bold, italic: null, underline: null, cell.Color, TableFontSize));
                            AlignText(text, cell.Align);
                            AppendTemplate(text, plan, cell.Content ?? string.Empty, cell.Format, cell.DateForm, cell.Thousands == true, cell.Uppercase == true, decimals: null);
                        });
                    });
                }
            }
        });
    }

    private TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>登记附加字体目录（只做一次）；系统字体由 QuestPDF 自行枚举。</summary>
    private void EnsureFonts()
    {
        if (_fontsRegistered)
        {
            return;
        }

        lock (_fontLock)
        {
            if (_fontsRegistered)
            {
                return;
            }

            QuestPDF.Settings.UseSystemFonts = options.Value.UseSystemFonts;
            QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
            if (options.Value.FontDirectory is { Length: > 0 } directory && Directory.Exists(directory))
            {
                FontManager.RegisterFontsFromDirectory(directory);
            }

            _fontsRegistered = true;
        }
    }
}

/// <summary>一条记录的 v2 渲染计划：二维码在这里预先编码，失败时在生成 PDF 之前就能报错。</summary>
internal sealed class PlanV2
{
    private PlanV2(PrintLayoutV2 layout, PrintRecord record, int recordIndex, PrintRenderContext context, TimeZoneInfo zone, PageInfo? page)
    {
        Layout = layout;
        Record = record;
        RecordIndex = recordIndex;
        Context = context;
        Zone = zone;
        Page = page;
        Section = page is null ? $"r{recordIndex}" : $"r{recordIndex}p{page.Number}";
    }

    public PrintLayoutV2 Layout { get; }

    public PrintRecord Record { get; }

    /// <summary>记录在请求中的序号（从 0 起）。</summary>
    public int RecordIndex { get; }

    /// <summary>多图模式下的页信息（第几张 / 共几张）；默认模式为空，页码交给 QuestPDF 按分节计算。</summary>
    public PageInfo? Page { get; }

    /// <summary>动态列表的分页规划；没有动态列表为空。</summary>
    public PrintDynamicTable? Dynamic { get; private set; }

    public PrintElementV2? DynamicElement { get; private set; }

    /// <summary>图片元素取第几张：多图模式下字段来源的图片随页码，其余按元素设置（默认第 1 张）。</summary>
    public int ImageIndex(PrintElementV2 element) =>
        Page is { } info && element.Source == PrintImageSources.Field ? info.Number : Math.Max(element.Index ?? 1, 1);

    public PrintRenderContext Context { get; }

    public TimeZoneInfo Zone { get; }

    /// <summary>QuestPDF 的分节名：页码与总页数按单据计。</summary>
    public string Section { get; }

    /// <summary>元素 ID（静态表格单元格为 <c>id/行/列</c>）→ 二维码 SVG。</summary>
    public Dictionary<string, string> Qr { get; } = new(StringComparer.Ordinal);

    /// <summary>占位符取值：系统变量 → 表头字段 → 引用展开路径；没有按空。</summary>
    public string? Lookup(string key)
    {
        if (key.StartsWith("sys.", StringComparison.Ordinal))
        {
            return Context.SystemValues.TryGetValue(key, out var system) ? system : null;
        }

        if (Record.Values.TryGetValue(key, out var value))
        {
            return value;
        }

        return Record.Related.TryGetValue(key, out var related) ? related : null;
    }

    public static PlanV2 Build(PrintLayoutV2 layout, PrintRecord record, int index, PrintRenderContext context, TimeZoneInfo zone, PageInfo? page)
    {
        var plan = new PlanV2(layout, record, index, context, zone, page);
        foreach (var element in layout.Elements)
        {
            switch (element.Type)
            {
                case PrintElementTypesV2.DynamicTable:
                    var margin = layout.Paper.Margin ?? PrintMargin.Default;
                    var top = margin.Top + (layout.Header?.HeightMm ?? 0);
                    var bodyHeight = layout.Paper.HeightMm - top - margin.Bottom - (layout.Footer?.HeightMm ?? 0);
                    plan.DynamicElement = element;
                    plan.Dynamic = PrintDynamicTable.Build(plan, element, bodyHeight - Math.Max(0, element.Y - top), bodyHeight);
                    break;
                case PrintElementTypesV2.QrCode:
                    plan.Encode(element.Id, element.Content, element, index);
                    break;
                case PrintElementTypesV2.Text when element.AsQr == true || element.Format == PrintFormats.QrCode:
                    plan.Encode(element.Id, element.Content, element, index);
                    break;
                case PrintElementTypesV2.StaticTable when element.Cells is { } cells:
                    for (var r = 0; r < cells.Count; r++)
                    {
                        for (var c = 0; c < cells[r].Count; c++)
                        {
                            if (cells[r][c].Format == PrintFormats.QrCode)
                            {
                                plan.Encode($"{element.Id}/{r}/{c}", cells[r][c].Content, element, index);
                            }
                        }
                    }

                    break;
            }
        }

        return plan;
    }

    private void Encode(string key, string? template, PrintElementV2 element, int recordIndex)
    {
        var content = string.Concat(PrintText.Parse(template ?? string.Empty).Select(part => !part.IsKey ? part.Text : Lookup(part.Text) ?? string.Empty));
        try
        {
            Qr[key] = BarcodeSvg.QrCode(content);
        }
        catch (BarcodeContentException exception)
        {
            throw new PrintRenderException(recordIndex, element.Id, exception.Message);
        }
    }
}

/// <summary>多图模式的页信息：当前是第几页、共几页。</summary>
internal sealed record PageInfo(int Number, int Total);

/// <summary>多图模式（方案 §2.5）：图片字段含多个文件时，每条数据按文件数量分页展开；张数不超过平台上限，至少一页。</summary>
internal static class PrintMultiImage
{
    public static int PageCount(PrintLayoutV2 layout, PrintRecord record, int cap)
    {
        var count = 1;
        foreach (var element in layout.Elements)
        {
            if (element.Type == PrintElementTypesV2.Image && element.Source == PrintImageSources.Field
                && element.Field is { } field && record.Attachments.TryGetValue(field, out var files))
            {
                count = Math.Max(count, files.Count);
            }
        }

        return Math.Min(count, cap);
    }
}
