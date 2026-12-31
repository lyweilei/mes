using System.Text.RegularExpressions;

namespace Platform.Kernel.Printing;

/// <summary>v1 版面升级到 v2 的结果：成功给出 <see cref="Layout"/>，否则 <see cref="Reason"/> 说明哪一项无法转换（设计器提示「旧版模板，需重新设计」）。</summary>
internal sealed record PrintLayoutUpgrade(PrintLayoutV2? Layout, string? Reason)
{
    public bool Succeeded => Layout is not null;
}

/// <summary>
/// v1 → v2 的读取兼容（ADR 0098）：纯函数，不改库。能一一对应的转换，不能的（一维码、内嵌图片、非常规纸张尺寸之外的情形）返回失败，
/// 由调用方保留原样。坐标换算：v1 坐标相对所属区域（页眉 / 正文 / 页脚）左上角，v2 相对纸张左上角。
/// </summary>
internal static partial class PrintLayoutUpgrader
{
    private const double DefaultFontSize = 10;
    private const double DefaultMargin = 10;
    private const double MinBandHeight = 5;

    public static PrintLayoutUpgrade Upgrade(PrintLayout v1)
    {
        ArgumentNullException.ThrowIfNull(v1);

        var area = PrintLayoutValidator.Area(v1.Paper);
        if (area.PageWidth <= 0 || area.PageHeight <= 0)
        {
            return Fail("paper");
        }

        var margin = v1.Paper.MarginMm ?? DefaultMargin;
        var paper = new PrintPaperV2
        {
            Size = v1.Paper.Size == PrintPaperSizes.A4 ? PrintPaperPresets.A4 : PrintPaperPresets.Custom,
            WidthMm = area.PageWidth,
            HeightMm = area.PageHeight,
            Orientation = v1.Paper.Orientation,
            Margin = new PrintMargin(margin, margin, margin, margin),
        };

        var elements = new List<PrintElementV2>(v1.Elements.Count);
        for (var index = 0; index < v1.Elements.Count; index++)
        {
            var source = v1.Elements[index];
            var (originX, originY) = source.Band switch
            {
                PrintBands.Header => (margin, margin),
                PrintBands.Footer => (margin, area.PageHeight - margin - area.FooterHeight),
                _ => (margin, margin + area.HeaderHeight),
            };
            if (Convert(source, index, originX, originY) is not { } element)
            {
                return Fail($"elements[{index}]");
            }

            elements.Add(element);
        }

        return new PrintLayoutUpgrade(
            new PrintLayoutV2
            {
                Paper = paper,
                Header = area.HeaderHeight > 0 ? new PrintHeaderFooter { HeightMm = Math.Max(MinBandHeight, area.HeaderHeight), BorderWidth = 0 } : null,
                Footer = area.FooterHeight > 0 ? new PrintHeaderFooter { HeightMm = Math.Max(MinBandHeight, area.FooterHeight), BorderWidth = 0 } : null,
                Elements = elements,
            },
            null);
    }

    private static PrintElementV2? Convert(PrintElement source, int z, double originX, double originY)
    {
        var repeat = source.Band != PrintBands.Body ? true : (bool?)null;
        var x = originX + source.X;
        var y = originY + source.Y;
        var fontSize = source.FontSize ?? DefaultFontSize;
        var baseElement = new PrintElementV2
        {
            Id = source.Id,
            Type = string.Empty,
            X = x,
            Y = y,
            Width = source.Width,
            Height = source.Height ?? 5,
            Z = z,
            RepeatEveryPage = repeat,
        };

        switch (source.Type)
        {
            case PrintElementTypes.Text:
                return baseElement with { Type = PrintElementTypesV2.Text, Content = Placeholders(source.Text), FontSize = fontSize, Bold = source.Bold, Align = source.Align };
            case PrintElementTypes.Field:
                return baseElement with
                {
                    Type = PrintElementTypesV2.Text,
                    Content = (source.Label ?? string.Empty) + "{{" + source.FieldKey + "}}",
                    FontSize = fontSize,
                    Bold = source.Bold,
                    Align = source.Align,
                };
            case PrintElementTypes.Barcode when source.BarcodeFormat == PrintBarcodeFormats.QrCode:
                return baseElement with { Type = PrintElementTypesV2.QrCode, Content = Placeholders(source.Text) };
            case PrintElementTypes.Line:
                return ConvertLine(source, baseElement);
            case PrintElementTypes.Table:
                return ConvertTable(source, baseElement, fontSize);
            default:
                // 一维码、内嵌图片没有对应组件
                return null;
        }
    }

    private static PrintElementV2 ConvertLine(PrintElement source, PrintElementV2 baseElement)
    {
        var height = source.Height ?? source.Width;
        return source.Shape switch
        {
            "rect" => baseElement with { Type = PrintElementTypesV2.Rect, Height = height },
            "vertical" => baseElement with { Type = PrintElementTypesV2.Line, X1 = baseElement.X, Y1 = baseElement.Y, X2 = baseElement.X, Y2 = baseElement.Y + height, Width = 0, Height = 0 },
            _ => baseElement with { Type = PrintElementTypesV2.Line, X1 = baseElement.X, Y1 = baseElement.Y, X2 = baseElement.X + source.Width, Y2 = baseElement.Y, Width = 0, Height = 0 },
        };
    }

    private static PrintElementV2 ConvertTable(PrintElement source, PrintElementV2 baseElement, double fontSize) =>
        baseElement with
        {
            Type = PrintElementTypesV2.DynamicTable,
            DataSource = source.DetailKey,
            RowHeight = source.RowHeight,
            ShowHeader = true,
            Columns =
            [
                .. (source.Columns ?? []).Select(column => new PrintColumn
                {
                    Title = column.Title,
                    Content = "{{" + column.FieldKey + "}}",
                    Width = column.Width,
                    HeaderStyle = new PrintTextStyle { FontSize = fontSize, Bold = true, Align = column.Align },
                    RowStyle = new PrintTextStyle { FontSize = fontSize, Align = column.Align },
                }),
            ],
        };

    /// <summary>v1 的 <c>{{page}}</c> / <c>{{pages}}</c> 是系统变量，v2 统一加 <c>sys.</c> 前缀。</summary>
    private static string? Placeholders(string? text) => text is null ? null : PagePlaceholder().Replace(text, "{{sys.$1}}");

    private static PrintLayoutUpgrade Fail(string reason) => new(null, reason);

    [GeneratedRegex("\\{\\{(pages?)\\}\\}", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex PagePlaceholder();
}
