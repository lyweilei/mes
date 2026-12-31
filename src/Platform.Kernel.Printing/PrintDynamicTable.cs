using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Platform.Kernel.Printing;

/// <summary>
/// 动态列表（BE-324）：按数据源行逐行打印，自动换页并在新页重复表头，支持序号列、自适应行高、数字 / 日期 / 二维码 / 图片列、
/// 每页小计与最后一页合计。QuestPDF 不会告诉我们每页放了哪些行，所以先按行高自己分页，每页一个表，页间强制换行；
/// 固定行高时分页与渲染完全一致，自适应行高按字数估算（估算偏差会让小计落在相邻一页，不影响数据正确）。
/// </summary>
internal sealed class PrintDynamicTable
{
    public const double IndexWidthMm = 12;
    private const double CellPaddingMm = 1;
    private const double PointToMm = 0.3528;
    private const double PageSafetyMm = 1;
    private const string SubtotalLabel = "小计";
    private const string TotalLabel = "合计";
    private const string IndexTitle = "序号";

    private readonly PlanV2 _plan;
    private readonly PrintElementV2 _element;
    private readonly IReadOnlyList<PrintColumn> _columns;
    private readonly List<double> _widths;
    private readonly List<RowData> _rows;
    private readonly bool _showIndex;
    private readonly bool _showHeader;
    private readonly bool _auto;
    private readonly double _rowHeight;
    private readonly Dictionary<(int Row, int Col), string> _qr = [];

    private PrintDynamicTable(PlanV2 plan, PrintElementV2 element)
    {
        _plan = plan;
        _element = element;
        _columns = element.Columns ?? [];
        _showIndex = element.ShowIndex == true;
        _showHeader = element.ShowHeader != false;
        _auto = element.AutoRowHeight == true;
        _rowHeight = element.RowHeight ?? 7;
        _widths = ColumnWidths(element, _columns, _showIndex);
        _rows = [.. SourceRows(plan, element).Select((values, index) => new RowData(index, values))];
    }

    /// <summary>每页一个表：每组是该页的行序号区间。</summary>
    public IReadOnlyList<Page> Pages { get; private set; } = [];

    public bool HasSubtotal => _columns.Any(column => column.Subtotal == true);

    public bool HasTotal => _columns.Any(column => column.Total == true);

    /// <summary>规划分页并预编码二维码列（内容无法编码时抛 <see cref="PrintRenderException"/>）。</summary>
    public static PrintDynamicTable Build(PlanV2 plan, PrintElementV2 element, double firstPageHeight, double nextPageHeight)
    {
        var table = new PrintDynamicTable(plan, element);
        table.EncodeQr();
        table.Pages = table.Paginate(firstPageHeight - PageSafetyMm, nextPageHeight - PageSafetyMm);
        return table;
    }

    public void Compose(IContainer container, Page page)
    {
        var showSubtotal = HasSubtotal;
        var showTotal = HasTotal && page.IsLast;
        var borderColor = _element.BorderStyle switch
        {
            PrintTableBorders.Light => _element.BorderColor ?? "#D9D9D9",
            PrintTableBorders.None => null,
            _ => _element.BorderColor ?? "#333333",
        };

        container.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var width in _widths)
                {
                    definition.ConstantColumn((float)width, Unit.Millimetre);
                }
            });

            if (_showHeader)
            {
                table.Header(header =>
                {
                    if (_showIndex)
                    {
                        TextCell(header.Cell(), IndexTitle, null, header: true, borderColor, fixedHeight: false);
                    }

                    foreach (var column in _columns)
                    {
                        TextCell(header.Cell(), column.Title, column.HeaderStyle, header: true, borderColor, fixedHeight: false);
                    }
                });
            }

            for (var index = page.Start; index < page.End; index++)
            {
                DrawRow(table, _rows[index], borderColor);
            }

            if (showSubtotal)
            {
                DrawSummaryRow(table, SubtotalLabel, _rows.Skip(page.Start).Take(page.End - page.Start), column => column.Subtotal == true, borderColor);
            }

            if (showTotal)
            {
                DrawSummaryRow(table, TotalLabel, _rows, column => column.Total == true, borderColor);
            }
        });
    }

    /// <summary>某一列的展示文本（含格式）；页码占位符不适用于明细行，按空处理。</summary>
    internal string CellText(RowData row, PrintColumn column)
    {
        var content = column.Content ?? string.Empty;
        return string.Concat(PrintText.Parse(content).Select(part =>
        {
            if (!part.IsKey)
            {
                return part.Text;
            }

            var raw = row.Values.TryGetValue(part.Text, out var value) ? value : _plan.Lookup(part.Text);
            return PrintValueFormatter.Format(raw, column.Format, column.DateForm, column.Thousands == true, column.Uppercase == true, column.Decimals, _plan.Zone);
        }));
    }

    private static IEnumerable<IReadOnlyDictionary<string, string?>> SourceRows(PlanV2 plan, PrintElementV2 element)
    {
        if (element.DataSource == PrintDataSources.Main)
        {
            return [plan.Record.Values];
        }

        return plan.Record.Details.TryGetValue(element.DataSource ?? string.Empty, out var rows) ? rows : [];
    }

    /// <summary>列宽：序号列固定宽度，自动列平分剩余；固定列合计超出时等比缩小。</summary>
    private static List<double> ColumnWidths(PrintElementV2 element, IReadOnlyList<PrintColumn> columns, bool showIndex)
    {
        var available = element.Width - (showIndex ? IndexWidthMm : 0);
        var fixedSum = columns.Where(column => column.Width is not null).Sum(column => column.Width!.Value);
        var autos = columns.Count(column => column.Width is null);
        var scale = autos == 0 && fixedSum > available ? available / fixedSum : 1;
        var autoWidth = autos > 0 ? Math.Max((available - fixedSum) / autos, 1) : 0;
        var widths = new List<double>();
        if (showIndex)
        {
            widths.Add(IndexWidthMm);
        }

        widths.AddRange(columns.Select(column => (column.Width ?? autoWidth) * scale));
        return widths;
    }

    private void EncodeQr()
    {
        for (var r = 0; r < _rows.Count; r++)
        {
            for (var c = 0; c < _columns.Count; c++)
            {
                if (_columns[c].Format != PrintFormats.QrCode)
                {
                    continue;
                }

                try
                {
                    _qr[(r, c)] = BarcodeSvg.QrCode(CellText(_rows[r], _columns[c]));
                }
                catch (BarcodeContentException exception)
                {
                    throw new PrintRenderException(_plan.RecordIndex, _element.Id, exception.Message);
                }
            }
        }
    }

    private List<Page> Paginate(double firstHeight, double nextHeight)
    {
        var headerHeight = _showHeader ? HeaderHeight() : 0;
        var summaryHeight = HasSubtotal ? _rowHeight : 0;
        var pages = new List<(int Start, int End, double Used, double Capacity)>();
        var start = 0;
        double used = 0;
        var capacity = firstHeight - headerHeight - summaryHeight;
        for (var index = 0; index < _rows.Count; index++)
        {
            var height = RowHeight(_rows[index]);
            if (index > start && used + height > capacity)
            {
                pages.Add((start, index, used, capacity));
                start = index;
                used = 0;
                capacity = nextHeight - headerHeight - summaryHeight;
            }

            used += height;
        }

        pages.Add((start, _rows.Count, used, capacity));

        // 合计行只在最后一页：放不下时把最后一行挪到新的一页，让它和合计在一起
        if (HasTotal && pages[^1] is var last && last.Used + _rowHeight > last.Capacity && last.End - last.Start > 1)
        {
            pages[^1] = (last.Start, last.End - 1, last.Used, last.Capacity);
            pages.Add((last.End - 1, last.End, 0, nextHeight - headerHeight - summaryHeight));
        }

        return [.. pages.Select((page, index) => new Page(page.Start, page.End, index == pages.Count - 1))];
    }

    private double HeaderHeight() =>
        Math.Max(_rowHeight, _columns.Select((column, index) => EstimateHeight(column.Title, _widths[index + (_showIndex ? 1 : 0)], column.HeaderStyle?.FontSize ?? 14, bold: column.HeaderStyle?.Bold ?? true)).DefaultIfEmpty(0).Max());

    private double RowHeight(RowData row)
    {
        if (!_auto)
        {
            return _rowHeight;
        }

        var height = _rowHeight;
        for (var c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            if (column.Format is PrintFormats.QrCode or PrintFormats.Image)
            {
                continue;
            }

            height = Math.Max(height, EstimateHeight(CellText(row, column), _widths[c + (_showIndex ? 1 : 0)], column.RowStyle?.FontSize ?? 12, column.RowStyle?.Bold ?? false));
        }

        return height;
    }

    /// <summary>按字数估算折行后的高度：全角字符占一个字号宽，其余约 0.55 个字号宽。</summary>
    internal static double EstimateHeight(string text, double widthMm, double fontSize, bool bold)
    {
        var usable = Math.Max((widthMm - (2 * CellPaddingMm)) / PointToMm, 1);
        var factor = bold ? 0.6 : 0.55;
        double lineWidth = 0;
        var lines = 1;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                lines++;
                lineWidth = 0;
                continue;
            }

            var width = (ch >= 0x2E80 ? 1.0 : factor) * fontSize;
            if (lineWidth + width > usable && lineWidth > 0)
            {
                lines++;
                lineWidth = 0;
            }

            lineWidth += width;
        }

        return (lines * fontSize * 1.15 * PointToMm) + (2 * CellPaddingMm);
    }

    private void DrawRow(TableDescriptor table, RowData row, string? borderColor)
    {
        if (_showIndex)
        {
            TextCell(table.Cell(), (row.Index + 1).ToString(CultureInfo.InvariantCulture), new PrintTextStyle { Align = PrintAligns.Center }, header: false, borderColor, fixedHeight: !_auto);
        }

        for (var c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            var cell = table.Cell();
            if (column.Format == PrintFormats.QrCode && _qr.TryGetValue((row.Index, c), out var svg))
            {
                var side = (float)Math.Max(_rowHeight - (2 * CellPaddingMm), 3);
                Box(cell, borderColor, header: false).Height((float)_rowHeight, Unit.Millimetre).AlignCenter().AlignMiddle()
                    .Width(side, Unit.Millimetre).Height(side, Unit.Millimetre).Svg(svg);
            }
            else if (column.Format == PrintFormats.Image)
            {
                var box = Box(cell, borderColor, header: false).Height((float)_rowHeight, Unit.Millimetre).Padding((float)CellPaddingMm, Unit.Millimetre);
                if (_plan.Context.Images.TryGetValue(PrintRenderContext.CellImageKey(_plan.RecordIndex, _element.Id, row.Index, c), out var bytes))
                {
                    PrintPdfRendererV2.DrawImageBytes(box, bytes, keepRatio: true);
                }
            }
            else
            {
                TextCell(cell, CellText(row, column), column.RowStyle, header: false, borderColor, fixedHeight: !_auto);
            }
        }
    }

    private void DrawSummaryRow(TableDescriptor table, string label, IEnumerable<RowData> rows, Func<PrintColumn, bool> selected, string? borderColor)
    {
        var data = rows.ToList();
        if (_showIndex)
        {
            TextCell(table.Cell(), label, new PrintTextStyle { Align = PrintAligns.Center, Bold = true }, header: false, borderColor, fixedHeight: true);
        }

        for (var c = 0; c < _columns.Count; c++)
        {
            var column = _columns[c];
            string text;
            if (!_showIndex && c == 0)
            {
                text = label;
            }
            else if (selected(column))
            {
                text = Sum(data, column);
            }
            else
            {
                text = string.Empty;
            }

            var style = new PrintTextStyle { FontSize = column.RowStyle?.FontSize, Bold = true, Align = !_showIndex && c == 0 ? PrintAligns.Center : column.RowStyle?.Align, Color = column.RowStyle?.Color };
            TextCell(table.Cell(), text, style, header: false, borderColor, fixedHeight: true);
        }
    }

    /// <summary>十进制精确求和；指定了小数位数按位数取整，否则保留各值中最多的小数位。展示格式沿用该列的千分位 / 大写设置。</summary>
    private string Sum(IEnumerable<RowData> rows, PrintColumn column)
    {
        decimal total = 0;
        var scale = 0;
        foreach (var row in rows)
        {
            var raw = Raw(row, column);
            if (raw is not null && decimal.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                total += value;
                scale = Math.Max(scale, (decimal.GetBits(value)[3] >> 16) & 0xFF);
            }
        }

        var places = column.Decimals ?? scale;
        var text = Math.Round(total, places, MidpointRounding.AwayFromZero).ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return PrintValueFormatter.Number(text, column.Thousands == true, column.Uppercase == true, decimals: null);
    }

    /// <summary>求和用的原始值：列内容是单个占位符时取该字段的值，否则取展示文本里能解析的部分。</summary>
    private string? Raw(RowData row, PrintColumn column)
    {
        var parts = PrintText.Parse(column.Content ?? string.Empty);
        if (parts is [{ IsKey: true } only])
        {
            return row.Values.TryGetValue(only.Text, out var value) ? value : _plan.Lookup(only.Text);
        }

        return string.Concat(parts.Select(part => part.IsKey ? (row.Values.TryGetValue(part.Text, out var v) ? v : _plan.Lookup(part.Text)) : part.Text));
    }

    private static IContainer Box(IContainer cell, string? borderColor, bool header)
    {
        var styled = cell;
        if (borderColor is not null)
        {
            styled = styled.Border(0.2f, Unit.Millimetre).BorderColor(borderColor);
        }

        return header ? styled.Background(Colors.Grey.Lighten3) : styled;
    }

    private void TextCell(IContainer cell, string text, PrintTextStyle? style, bool header, string? borderColor, bool fixedHeight)
    {
        var box = Box(cell, borderColor, header).MinHeight((float)_rowHeight, Unit.Millimetre).Padding((float)CellPaddingMm, Unit.Millimetre).AlignMiddle();
        box.Text(descriptor =>
        {
            descriptor.DefaultTextStyle(textStyle => PrintPdfRendererV2.ApplyTextStyle(textStyle, style?.FontSize, style?.Bold ?? header, italic: null, underline: null, style?.Color, header ? 14 : 12));
            PrintPdfRendererV2.AlignText(descriptor, style?.Align);
            if (fixedHeight)
            {
                descriptor.ClampLines(1);
            }

            descriptor.Span(text);
        });
    }

    internal sealed record RowData(int Index, IReadOnlyDictionary<string, string?> Values);

    /// <summary>一页的行区间 <c>[Start, End)</c>。</summary>
    internal sealed record Page(int Start, int End, bool IsLast);
}
