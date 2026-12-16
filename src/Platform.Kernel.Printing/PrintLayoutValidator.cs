using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Platform.Kernel.Printing;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印版面的内容校验（BE-302）：纯函数。纸张与区域尺寸合理、元素在所属区域内、各类型的必填项齐全、内嵌图片大小受限。
/// 字段键不在这里核对：字段可能在模板保存后被删除，渲染时缺失的值按空处理；明细表键是代码声明的，保存时必须存在。
/// </summary>
internal static partial class PrintLayoutValidator
{
    public const int MaxElements = 200;
    public const int MaxColumns = 20;
    public const int MaxTextLength = 500;
    public const int MaxImageBytes = 200 * 1024;
    public const int MaxTotalImageBytes = 1024 * 1024;
    public const double MinCustomMm = 20;
    public const double MaxCustomMm = 1000;
    public const double Tolerance = 0.01;

    public static IReadOnlyList<FieldError> Validate(PrintLayout layout, PrintObjectDefinition printObject)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(printObject);

        var errors = new List<FieldError>();
        if (!CheckPaper(errors, layout.Paper, out var area))
        {
            return errors;
        }

        if (layout.Elements.Count > MaxElements)
        {
            errors.Add(FieldError.Validation("elements", "validation.max_rows", Args("max", MaxElements)));
            return errors;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var tableCount = 0;
        long imageBytes = 0;
        for (var index = 0; index < layout.Elements.Count; index++)
        {
            var element = layout.Elements[index];
            var path = $"elements[{index}]";
            if (string.IsNullOrWhiteSpace(element.Id) || element.Id.Length > 40)
            {
                errors.Add(FieldError.Validation($"{path}.id", "validation.required"));
            }
            else if (!ids.Add(element.Id))
            {
                errors.Add(FieldError.Validation($"{path}.id", "validation.duplicated"));
            }

            if (!PrintElementTypes.All.Contains(element.Type))
            {
                errors.Add(FieldError.Validation($"{path}.type", "validation.option_invalid"));
                continue;
            }

            if (!CheckPlacement(errors, path, element, layout.Paper, area))
            {
                continue;
            }

            CheckStyle(errors, path, element);
            switch (element.Type)
            {
                case PrintElementTypes.Text:
                    CheckTemplateText(errors, $"{path}.text", element.Text);
                    break;
                case PrintElementTypes.Field:
                    CheckKey(errors, $"{path}.fieldKey", element.FieldKey);
                    CheckMax(errors, $"{path}.label", element.Label, 50, required: false);
                    break;
                case PrintElementTypes.Barcode:
                    CheckBarcode(errors, path, element);
                    break;
                case PrintElementTypes.Image:
                    imageBytes += CheckImage(errors, path, element);
                    break;
                case PrintElementTypes.Line:
                    if (element.Shape is not (null or "horizontal" or "vertical" or "rect"))
                    {
                        errors.Add(FieldError.Validation($"{path}.shape", "validation.option_invalid"));
                    }

                    break;
                case PrintElementTypes.Table:
                    tableCount++;
                    CheckTable(errors, path, element, printObject);
                    break;
            }
        }

        if (tableCount > 1)
        {
            errors.Add(FieldError.Validation("elements", "validation.max", Args("max", 1)));
        }

        if (imageBytes > MaxTotalImageBytes)
        {
            errors.Add(FieldError.Validation("elements", "validation.max", Args("max", MaxTotalImageBytes / 1024 + " KB")));
        }

        return errors;
    }

    /// <summary>纸张换算：返回可用区域（毫米）。</summary>
    public static PrintArea Area(PrintPaper paper)
    {
        var (width, height) = PrintPaperSizes.StandardSize(paper.Size) ?? (paper.WidthMm ?? 0, paper.HeightMm ?? 0);
        if (paper.Orientation == PrintOrientations.Landscape)
        {
            (width, height) = (height, width);
        }

        var margin = paper.MarginMm ?? 10;
        var header = paper.HeaderHeightMm ?? 0;
        var footer = paper.FooterHeightMm ?? 0;
        return new PrintArea(width, height, margin, header, footer);
    }

    private static bool CheckPaper(List<FieldError> errors, PrintPaper paper, out PrintArea area)
    {
        area = default;
        if (!PrintPaperSizes.All.Contains(paper.Size))
        {
            errors.Add(FieldError.Validation("paper.size", "validation.option_invalid"));
            return false;
        }

        if (paper.Orientation is not (null or PrintOrientations.Portrait or PrintOrientations.Landscape))
        {
            errors.Add(FieldError.Validation("paper.orientation", "validation.option_invalid"));
            return false;
        }

        if (paper.Size == PrintPaperSizes.Custom)
        {
            CheckRange(errors, "paper.widthMm", paper.WidthMm, MinCustomMm, MaxCustomMm, required: true);
            CheckRange(errors, "paper.heightMm", paper.HeightMm, MinCustomMm, MaxCustomMm, required: true);
        }

        CheckRange(errors, "paper.marginMm", paper.MarginMm, 0, 50, required: false);
        CheckRange(errors, "paper.headerHeightMm", paper.HeaderHeightMm, 0, 200, required: false);
        CheckRange(errors, "paper.footerHeightMm", paper.FooterHeightMm, 0, 200, required: false);
        if (errors.Count > 0)
        {
            return false;
        }

        area = Area(paper);
        if (area.ContentWidth < 10 || area.BodyHeight < 10)
        {
            errors.Add(FieldError.Validation("paper.marginMm", "validation.max", Args("max", 0)));
            return false;
        }

        return true;
    }

    private const double MinAutoColumnWidth = 1;

    private static bool CheckPlacement(List<FieldError> errors, string path, PrintElement element, PrintPaper paper, PrintArea area)
    {
        var valid = true;
        if (!PrintBands.All.Contains(element.Band))
        {
            errors.Add(FieldError.Validation($"{path}.band", "validation.option_invalid"));
            return false;
        }

        var bandHeight = element.Band switch
        {
            PrintBands.Header => area.HeaderHeight,
            PrintBands.Footer => area.FooterHeight,
            _ => area.BodyHeight,
        };
        if (element.Band != PrintBands.Body && bandHeight <= 0)
        {
            errors.Add(FieldError.Validation($"{path}.band", "validation.option_invalid"));
            return false;
        }

        if (element.Type == PrintElementTypes.Table && element.Band != PrintBands.Body)
        {
            errors.Add(FieldError.Validation($"{path}.band", "validation.option_invalid"));
            return false;
        }

        valid &= CheckNumber(errors, $"{path}.x", element.X, 0, area.ContentWidth);
        // 起点必须落在所在区域内；只有主体区的表格高度可跨页向下延伸
        var unbounded = element.Band == PrintBands.Body && element.Type == PrintElementTypes.Table;
        var maxY = bandHeight;
        valid &= CheckNumber(errors, $"{path}.y", element.Y, 0, maxY);
        valid &= CheckNumber(errors, $"{path}.width", element.Width, 1, area.ContentWidth);
        if (valid && element.X + element.Width > area.ContentWidth + Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.width", "validation.max", Args("max", Math.Round(area.ContentWidth - element.X, 2))));
            valid = false;
        }

        var heightRequired = element.Type is PrintElementTypes.Barcode or PrintElementTypes.Image;
        if (element.Height is { } height)
        {
            valid &= CheckNumber(errors, $"{path}.height", height, 0.1, unbounded ? 10000 : bandHeight);
            if (valid && !unbounded && element.Y + height > bandHeight + Tolerance)
            {
                errors.Add(FieldError.Validation($"{path}.height", "validation.max", Args("max", Math.Round(bandHeight - element.Y, 2))));
                valid = false;
            }
        }
        else if (heightRequired)
        {
            errors.Add(FieldError.Validation($"{path}.height", "validation.required"));
            valid = false;
        }

        _ = paper;
        return valid;
    }

    private static void CheckStyle(List<FieldError> errors, string path, PrintElement element)
    {
        if (element.FontSize is { } size)
        {
            CheckRange(errors, $"{path}.fontSize", size, 4, 72, required: false);
        }

        if (element.Align is not null && !PrintAligns.All.Contains(element.Align))
        {
            errors.Add(FieldError.Validation($"{path}.align", "validation.option_invalid"));
        }
    }

    private static void CheckBarcode(List<FieldError> errors, string path, PrintElement element)
    {
        if (element.BarcodeFormat is null || !PrintBarcodeFormats.All.Contains(element.BarcodeFormat))
        {
            errors.Add(FieldError.Validation($"{path}.barcodeFormat", "validation.option_invalid"));
        }

        CheckTemplateText(errors, $"{path}.text", element.Text);
        if (element.BarcodeFormat == PrintBarcodeFormats.Code128 && element.ShowText == true && element.Height is { } height
            && height - PrintPdfRenderer.CaptionHeightMm(element) < MinBarHeight)
        {
            // 条码与文字挤在同一高度内，放不下会让版面计算失败
            errors.Add(FieldError.Validation($"{path}.height", "validation.min", Args("min", Math.Ceiling(PrintPdfRenderer.CaptionHeightMm(element) + MinBarHeight))));
        }
    }

    private const double MinBarHeight = 3;

    private static long CheckImage(List<FieldError> errors, string path, PrintElement element)
    {
        var match = element.ImageData is null ? null : ImageDataPattern().Match(element.ImageData);
        if (match is not { Success: true })
        {
            errors.Add(FieldError.Validation($"{path}.imageData", "validation.pattern"));
            return 0;
        }

        var base64 = match.Groups["data"].Value;
        var maxChars = (MaxImageBytes + 2) / 3 * 4;
        if (base64.Length > maxChars)
        {
            errors.Add(FieldError.Validation($"{path}.imageData", "validation.max", Args("max", MaxImageBytes / 1024 + " KB")));
            return 0;
        }

        var buffer = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, buffer, out var written))
        {
            errors.Add(FieldError.Validation($"{path}.imageData", "validation.pattern"));
            return 0;
        }

        if (written > MaxImageBytes)
        {
            errors.Add(FieldError.Validation($"{path}.imageData", "validation.max", Args("max", MaxImageBytes / 1024 + " KB")));
        }
        else if (!IsReadableImage(buffer.AsSpan(0, written)))
        {
            errors.Add(FieldError.Validation($"{path}.imageData", "validation.pattern"));
        }

        return written;
    }

    /// <summary>真的是 PNG / JPEG 且能解码（QuestPDF 解码失败会让整份文档渲染失败）。</summary>
    private static bool IsReadableImage(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        ReadOnlySpan<byte> jpeg = [0xFF, 0xD8, 0xFF];
        if (!bytes.StartsWith(png) && !bytes.StartsWith(jpeg))
        {
            return false;
        }

        try
        {
            using var image = QuestPDF.Infrastructure.Image.FromBinaryData(bytes.ToArray());
            return image is not null;
        }
#pragma warning disable CA1031 // 解码器对损坏数据抛出的异常类型不固定，一律视为不可读
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    private static void CheckTable(List<FieldError> errors, string path, PrintElement element, PrintObjectDefinition printObject)
    {
        if (string.IsNullOrWhiteSpace(element.DetailKey))
        {
            errors.Add(FieldError.Validation($"{path}.detailKey", "validation.required"));
        }
        else if (!printObject.Details.Any(detail => detail.Key == element.DetailKey))
        {
            errors.Add(FieldError.Validation($"{path}.detailKey", "validation.option_invalid"));
        }

        CheckRange(errors, $"{path}.rowHeight", element.RowHeight, 3, 50, required: false);
        var columns = element.Columns;
        if (columns is null or { Count: 0 })
        {
            errors.Add(FieldError.Validation($"{path}.columns", "validation.min_rows", Args("min", 1)));
            return;
        }

        if (columns.Count > MaxColumns)
        {
            errors.Add(FieldError.Validation($"{path}.columns", "validation.max_rows", Args("max", MaxColumns)));
            return;
        }

        double fixedWidth = 0;
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var columnPath = $"{path}.columns[{index}]";
            CheckMax(errors, $"{columnPath}.title", column.Title, 50, required: true);
            CheckKey(errors, $"{columnPath}.fieldKey", column.FieldKey);
            if (column.Align is not null && !PrintAligns.All.Contains(column.Align))
            {
                errors.Add(FieldError.Validation($"{columnPath}.align", "validation.option_invalid"));
            }

            if (column.Width is { } width)
            {
                if (CheckNumber(errors, $"{columnPath}.width", width, 3, element.Width))
                {
                    fixedWidth += width;
                }
            }
        }

        var autoColumns = columns.Count(column => column.Width is null);
        if (fixedWidth + autoColumns * MinAutoColumnWidth > element.Width + Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.columns", "validation.max", Args("max", Math.Round(element.Width - autoColumns * MinAutoColumnWidth, 2))));
        }
    }

    private static void CheckTemplateText(List<FieldError> errors, string path, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            errors.Add(FieldError.Validation(path, "validation.required"));
        }
        else if (text.Length > MaxTextLength)
        {
            errors.Add(FieldError.Validation(path, "validation.max_length", Args("max", MaxTextLength)));
        }
    }

    private static void CheckKey(List<FieldError> errors, string path, string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            errors.Add(FieldError.Validation(path, "validation.required"));
        }
        else if (!KeyPattern().IsMatch(key))
        {
            errors.Add(FieldError.Validation(path, "validation.pattern"));
        }
    }

    private static void CheckMax(List<FieldError> errors, string path, string? value, int max, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add(FieldError.Validation(path, "validation.required"));
            }
        }
        else if (value.Length > max)
        {
            errors.Add(FieldError.Validation(path, "validation.max_length", Args("max", max)));
        }
    }

    private static void CheckRange(List<FieldError> errors, string path, double? value, double min, double max, bool required)
    {
        if (value is null)
        {
            if (required)
            {
                errors.Add(FieldError.Validation(path, "validation.required"));
            }

            return;
        }

        CheckNumber(errors, path, value.Value, min, max);
    }

    private static bool CheckNumber(List<FieldError> errors, string path, double value, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            errors.Add(FieldError.Validation(path, "validation.decimal"));
            return false;
        }

        if (value < min - Tolerance)
        {
            errors.Add(FieldError.Validation(path, "validation.min", Args("min", min)));
            return false;
        }

        if (value > max + Tolerance)
        {
            errors.Add(FieldError.Validation(path, "validation.max", Args("max", Math.Round(max, 2))));
            return false;
        }

        return true;
    }

    private static Dictionary<string, object?> Args(string name, object? value) => new(StringComparer.Ordinal) { [name] = value };

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,39}(\\.[A-Za-z0-9_]{1,40}){0,2}$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^data:image/(png|jpeg);base64,(?<data>[A-Za-z0-9+/]+={0,2})$", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex ImageDataPattern();
}

/// <summary>纸张换算后的尺寸（毫米）。</summary>
internal readonly record struct PrintArea(double PageWidth, double PageHeight, double Margin, double HeaderHeight, double FooterHeight)
{
    public double ContentWidth => PageWidth - (2 * Margin);

    public double BodyHeight => PageHeight - (2 * Margin) - HeaderHeight - FooterHeight;
}
