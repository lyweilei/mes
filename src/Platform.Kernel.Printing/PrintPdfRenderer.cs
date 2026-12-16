using Microsoft.Extensions.Options;
using Platform.Kernel.Printing;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Platform.Kernel.Printing;

/// <summary>
/// 把版面与记录渲染成 PDF（QuestPDF）：每条记录从新的一页开始（标签纸即一条记录一张），页眉页脚每页重复，
/// 正文里的固定元素只印在该记录的第一页，明细表自动换页并在新页重复表头。纯 CPU 计算，不访问数据库；单例。
/// </summary>
internal sealed class PrintPdfRenderer(IOptions<PrintOptions> options)
{
    private const float DefaultFontSize = 10;
    private const float DefaultRowHeight = 7;
    private const float CellPaddingMm = 1;
    private const float LineWidthPt = 0.75f;

    private static readonly Lock _fontLock = new();
    private static bool _fontsRegistered;

    static PrintPdfRenderer() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>渲染。条码内容无法编码时抛出 <see cref="PrintRenderException"/>（指明记录序号与元素）。</summary>
    public byte[] Render(PrintLayout layout, IReadOnlyList<PrintRecord> records)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0)
        {
            throw new ArgumentException("至少需要一条记录。", nameof(records));
        }

        EnsureFonts();
        var area = PrintLayoutValidator.Area(layout.Paper);
        var plans = records.Select((record, index) => RecordPlan.Build(layout, record, index)).ToList();
        var families = options.Value.FontFamilies is { Length: > 0 } configured ? configured : new PrintOptions().FontFamilies;

        var document = Document.Create(container =>
        {
            foreach (var plan in plans)
            {
                container.Page(page =>
                {
                    page.Size(new PageSize((float)area.PageWidth, (float)area.PageHeight, Unit.Millimetre));
                    page.Margin((float)area.Margin, Unit.Millimetre);
                    page.DefaultTextStyle(style => style.FontFamily(families).FontSize(DefaultFontSize).LineHeight(1.15f));
                    if (area.HeaderHeight > 0)
                    {
                        page.Header().Height((float)area.HeaderHeight, Unit.Millimetre).Element(band => ComposeBand(band, plan, PrintBands.Header, (float)area.HeaderHeight));
                    }

                    page.Content().Section(plan.Section).Element(body => ComposeBody(body, plan, (float)area.BodyHeight));
                    if (area.FooterHeight > 0)
                    {
                        page.Footer().Height((float)area.FooterHeight, Unit.Millimetre).Element(band => ComposeBand(band, plan, PrintBands.Footer, (float)area.FooterHeight));
                    }
                });
            }
        });
        return document.GeneratePdf();
    }

    private static void ComposeBand(IContainer band, RecordPlan plan, string bandName, float height)
    {
        band.Layers(layers =>
        {
            layers.PrimaryLayer().Height(height, Unit.Millimetre);
            foreach (var element in plan.Layout.Elements.Where(item => item.Band == bandName))
            {
                layers.Layer().Element(slot => ComposeElement(slot, plan, element));
            }
        });
    }

    private static void ComposeBody(IContainer body, RecordPlan plan, float bodyHeight)
    {
        body.Layers(layers =>
        {
            var table = plan.Layout.Elements.FirstOrDefault(item => item.Band == PrintBands.Body && item.Type == PrintElementTypes.Table);
            if (table is null)
            {
                layers.PrimaryLayer().Height(bodyHeight, Unit.Millimetre);
            }
            else
            {
                // 主层至少占满主体区，短表格下方的固定元素才有地方放
                layers.PrimaryLayer().MinHeight(bodyHeight, Unit.Millimetre).Element(slot => ComposeTable(slot, plan, table));
            }

            // 固定元素只印在第一页：续页只剩表格
            foreach (var element in plan.Layout.Elements.Where(item => item.Band == PrintBands.Body && item.Type != PrintElementTypes.Table))
            {
                layers.Layer().ShowOnce().Element(slot => ComposeElement(slot, plan, element));
            }
        });
    }

    /// <summary>把元素放到版面坐标上：左、上留白，再限定宽高。</summary>
    private static IContainer Place(IContainer slot, PrintElement element)
    {
        var placed = slot.PaddingLeft((float)element.X, Unit.Millimetre).PaddingTop((float)element.Y, Unit.Millimetre).Width((float)element.Width, Unit.Millimetre);
        return element.Height is { } height ? placed.Height((float)height, Unit.Millimetre) : placed;
    }

    private static void ComposeElement(IContainer slot, RecordPlan plan, PrintElement element)
    {
        var box = Place(slot, element);
        switch (element.Type)
        {
            case PrintElementTypes.Text:
                DrawText(box, plan, element, element.Text ?? "");
                break;
            case PrintElementTypes.Field:
                DrawText(box, plan, element, (element.Label ?? "") + "{{" + element.FieldKey + "}}");
                break;
            case PrintElementTypes.Barcode:
                DrawBarcode(box, plan, element);
                break;
            case PrintElementTypes.Image:
                if (ImageBytes(element.ImageData) is { } bytes)
                {
                    box.Image(bytes).FitArea();
                }

                break;
            case PrintElementTypes.Line:
                DrawLine(box, element);
                break;
        }
    }

    private static void DrawText(IContainer box, RecordPlan plan, PrintElement element, string template)
    {
        var parts = PrintText.Parse(template);
        box.Text(text =>
        {
            text.DefaultTextStyle(style => Style(style, element));
            switch (element.Align)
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

            foreach (var part in parts)
            {
                if (!part.IsKey)
                {
                    text.Span(part.Text);
                }
                else if (part.Text == PrintText.PageToken)
                {
                    text.PageNumberWithinSection(plan.Section);
                }
                else if (part.Text == PrintText.PagesToken)
                {
                    text.TotalPagesWithinSection(plan.Section);
                }
                else
                {
                    text.Span(plan.Record.Values.TryGetValue(part.Text, out var value) ? value ?? "" : "");
                }
            }
        });
    }

    private static TextStyle Style(TextStyle style, PrintElement element)
    {
        style = style.FontSize((float)(element.FontSize ?? DefaultFontSize));
        return element.Bold == true ? style.Bold() : style;
    }

    private static void DrawBarcode(IContainer box, RecordPlan plan, PrintElement element)
    {
        var svg = plan.Barcodes[element.Id];
        if (element.BarcodeFormat == PrintBarcodeFormats.QrCode)
        {
            var side = (float)Math.Min(element.Width, element.Height ?? element.Width);
            box.AlignLeft().AlignTop().Width(side, Unit.Millimetre).Height(side, Unit.Millimetre).Svg(svg);
            return;
        }

        var fontSize = (float)(element.FontSize ?? 8);
        box.Column(column =>
        {
            column.Item().Height((float)BarHeightMm(element), Unit.Millimetre).Svg(svg);
            if (element.ShowText == true)
            {
                column.Item().AlignCenter().Text(plan.BarcodeText[element.Id]).FontSize(fontSize);
            }
        });
    }

    /// <summary>一维码条本身的高度：元素高度减去下方文字占用（字号 × 1.3，磅换毫米）。</summary>
    internal static double BarHeightMm(PrintElement element)
    {
        var height = element.Height ?? 10;
        return element.ShowText == true ? Math.Max(height - CaptionHeightMm(element), height * 0.3) : height;
    }

    /// <summary>条码下方可读文字占用的高度（字号 × 1.3，磅换毫米）。</summary>
    internal static double CaptionHeightMm(PrintElement element) => (element.FontSize ?? 8) * 0.3528 * 1.3;

    private static void DrawLine(IContainer box, PrintElement element)
    {
        switch (element.Shape)
        {
            case "vertical":
                box.AlignLeft().BorderLeft(LineWidthPt).Height((float)(element.Height ?? 1), Unit.Millimetre);
                break;
            case "rect":
                box.Border(LineWidthPt);
                break;
            default:
                box.BorderBottom(LineWidthPt);
                break;
        }
    }

    private static void ComposeTable(IContainer slot, RecordPlan plan, PrintElement element)
    {
        var columns = element.Columns ?? [];
        var rows = plan.Record.Details.TryGetValue(element.DetailKey ?? "", out var detail) ? detail : [];
        var rowHeight = (float)(element.RowHeight ?? DefaultRowHeight);
        var fixedWidth = columns.Where(column => column.Width is not null).Sum(column => column.Width!.Value);
        var flexible = columns.Count(column => column.Width is null);
        var flexibleWidth = flexible > 0 ? Math.Max((element.Width - fixedWidth) / flexible, 1) : 0;

        Place(slot, element with { Height = null }).Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var column in columns)
                {
                    definition.ConstantColumn((float)(column.Width ?? flexibleWidth), Unit.Millimetre);
                }
            });

            table.Header(header =>
            {
                foreach (var column in columns)
                {
                    header.Cell().Element(cell => Cell(cell, rowHeight, column.Align, element, bold: true, fill: Colors.Grey.Lighten3)).Text(column.Title);
                }
            });

            foreach (var row in rows)
            {
                foreach (var column in columns)
                {
                    var value = row.TryGetValue(column.FieldKey, out var text) ? text ?? "" : "";
                    table.Cell().Element(cell => Cell(cell, rowHeight, column.Align, element, bold: false, fill: null)).Text(value);
                }
            }
        });
    }

    private static IContainer Cell(IContainer cell, float rowHeight, string? align, PrintElement element, bool bold, string? fill)
    {
        var styled = cell.Border(LineWidthPt).BorderColor(Colors.Grey.Medium);
        if (fill is not null)
        {
            styled = styled.Background(fill);
        }

        styled = styled.MinHeight(rowHeight, Unit.Millimetre).Padding(CellPaddingMm, Unit.Millimetre).AlignMiddle();
        styled = align switch
        {
            PrintAligns.Right => styled.AlignRight(),
            PrintAligns.Center => styled.AlignCenter(),
            _ => styled.AlignLeft(),
        };
        return styled.DefaultTextStyle(style => bold ? Style(style, element).Bold() : Style(style, element));
    }

    private static byte[]? ImageBytes(string? dataUri)
    {
        var comma = dataUri?.IndexOf(',', StringComparison.Ordinal) ?? -1;
        return comma < 0 ? null : Convert.FromBase64String(dataUri![(comma + 1)..]);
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

            // QuestPDF 2026.9 起默认不用系统字体且缺字体会抛异常：这里按配置启用系统字体，缺失时回退到列表里下一个可用字体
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

/// <summary>渲染时发现的、需要用户修正的问题（条码内容）。</summary>
internal sealed class PrintRenderException(int recordIndex, string elementId, string reason) : Exception(reason)
{
    public int RecordIndex { get; } = recordIndex;

    public string ElementId { get; } = elementId;
}

/// <summary>一条记录的渲染计划：条码在这里预先编码，失败时在生成 PDF 之前就能报错。</summary>
internal sealed class RecordPlan
{
    private RecordPlan(PrintLayout layout, PrintRecord record, string section)
    {
        Layout = layout;
        Record = record;
        Section = section;
    }

    public PrintLayout Layout { get; }

    public PrintRecord Record { get; }

    /// <summary>QuestPDF 的分节名：页码与总页数按单据计。</summary>
    public string Section { get; }

    public Dictionary<string, string> Barcodes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> BarcodeText { get; } = new(StringComparer.Ordinal);

    public static RecordPlan Build(PrintLayout layout, PrintRecord record, int index)
    {
        var plan = new RecordPlan(layout, record, $"r{index}");
        foreach (var element in layout.Elements.Where(item => item.Type == PrintElementTypes.Barcode))
        {
            var content = PrintText.Resolve(element.Text ?? "", record.Values);
            try
            {
                plan.Barcodes[element.Id] = element.BarcodeFormat == PrintBarcodeFormats.QrCode ? BarcodeSvg.QrCode(content) : BarcodeSvg.Code128(content, PrintPdfRenderer.BarHeightMm(element) / element.Width);
            }
            catch (BarcodeContentException exception)
            {
                throw new PrintRenderException(index, element.Id, exception.Message);
            }

            plan.BarcodeText[element.Id] = content;
        }

        return plan;
    }
}
