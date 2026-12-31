using System.Text.RegularExpressions;
using BuildingBlocks.Errors;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印版面 v2 的内容校验（BE-322）：纯函数。纸张、页眉页脚、各组件的必填项与取值范围、位置跟随、每模板至多一个动态列表。
/// 字段键不在这里核对存在性：字段可能在模板保存后被删除，渲染时缺失的值按空处理；动态列表的明细表键是代码声明的，保存时必须存在。
/// </summary>
internal static partial class PrintLayoutV2Validator
{
    public const int MaxElements = 200;
    public const int MaxColumns = 20;
    public const int MaxTableRows = 50;
    public const int MaxTextLength = 500;
    public const double MinCustomMm = 20;
    public const double MaxCustomMm = 1000;
    public const double Tolerance = 0.01;

    private static readonly string[] _followTargets =
        [PrintElementTypesV2.Text, PrintElementTypesV2.Line, PrintElementTypesV2.Rect, PrintElementTypesV2.StaticTable, PrintElementTypesV2.DynamicTable];

    public static IReadOnlyList<FieldError> Validate(PrintLayoutV2 layout, PrintObjectDefinition printObject)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(printObject);

        var errors = new List<FieldError>();
        if (layout.Version != PrintLayoutV2.CurrentVersion)
        {
            errors.Add(FieldError.Validation("version", "validation.option_invalid"));
            return errors;
        }

        if (layout.Mode is not null && !PrintModes.All.Contains(layout.Mode))
        {
            errors.Add(FieldError.Validation("mode", "validation.option_invalid"));
        }

        if (!CheckPaper(errors, layout.Paper) | !CheckBand(errors, "header", layout.Header) | !CheckBand(errors, "footer", layout.Footer))
        {
            return errors;
        }

        var paper = layout.Paper;
        var margin = paper.Margin ?? PrintMargin.Default;
        var reserved = (layout.Header?.HeightMm ?? 0) + (layout.Footer?.HeightMm ?? 0);
        if (paper.WidthMm - margin.Left - margin.Right < 10 || paper.HeightMm - margin.Top - margin.Bottom - reserved < 10)
        {
            errors.Add(FieldError.Validation("paper.margin", "validation.max", Args("max", 0)));
            return errors;
        }

        if (layout.Elements.Count > MaxElements)
        {
            errors.Add(FieldError.Validation("elements", "validation.max_rows", Args("max", MaxElements)));
            return errors;
        }

        var byId = new Dictionary<string, PrintElementV2>(StringComparer.Ordinal);
        for (var index = 0; index < layout.Elements.Count; index++)
        {
            var element = layout.Elements[index];
            var path = $"elements[{index}]";
            if (string.IsNullOrWhiteSpace(element.Id) || element.Id.Length > 40)
            {
                errors.Add(FieldError.Validation($"{path}.id", "validation.required"));
            }
            else if (!byId.TryAdd(element.Id, element))
            {
                errors.Add(FieldError.Validation($"{path}.id", "validation.duplicated"));
            }

            if (!PrintElementTypesV2.All.Contains(element.Type))
            {
                errors.Add(FieldError.Validation($"{path}.type", "validation.option_invalid"));
                continue;
            }

            CheckElement(errors, path, element, paper, printObject);
        }

        if (layout.Elements.Count(item => item.Type == PrintElementTypesV2.DynamicTable) > 1)
        {
            errors.Add(FieldError.Validation("elements", "validation.max", Args("max", 1)));
        }

        for (var index = 0; index < layout.Elements.Count; index++)
        {
            CheckFollow(errors, $"elements[{index}]", layout.Elements[index], byId);
        }

        if (layout.Mode == PrintModes.MultiImage
            && !layout.Elements.Any(item => item.Type == PrintElementTypesV2.Image && item.Source == PrintImageSources.Field))
        {
            errors.Add(FieldError.Validation("mode", "validation.required"));
        }

        return errors;
    }

    private static bool CheckPaper(List<FieldError> errors, PrintPaperV2 paper)
    {
        var before = errors.Count;
        if (!PrintPaperPresets.All.Contains(paper.Size))
        {
            errors.Add(FieldError.Validation("paper.size", "validation.option_invalid"));
            return false;
        }

        if (paper.Orientation is not (null or PrintOrientations.Portrait or PrintOrientations.Landscape))
        {
            errors.Add(FieldError.Validation("paper.orientation", "validation.option_invalid"));
        }

        CheckNumber(errors, "paper.widthMm", paper.WidthMm, MinCustomMm, MaxCustomMm);
        CheckNumber(errors, "paper.heightMm", paper.HeightMm, MinCustomMm, MaxCustomMm);
        if (errors.Count == before && PrintPaperPresets.Standard(paper.Size) is { } standard)
        {
            var portrait = Math.Abs(paper.WidthMm - standard.Width) < Tolerance && Math.Abs(paper.HeightMm - standard.Height) < Tolerance;
            var landscape = Math.Abs(paper.WidthMm - standard.Height) < Tolerance && Math.Abs(paper.HeightMm - standard.Width) < Tolerance;
            if (!portrait && !landscape)
            {
                errors.Add(FieldError.Validation("paper.size", "validation.option_invalid"));
            }
        }

        if (paper.Margin is { } margin)
        {
            CheckNumber(errors, "paper.margin.top", margin.Top, 0, 50);
            CheckNumber(errors, "paper.margin.bottom", margin.Bottom, 0, 50);
            CheckNumber(errors, "paper.margin.left", margin.Left, 0, 50);
            CheckNumber(errors, "paper.margin.right", margin.Right, 0, 50);
        }

        CheckColor(errors, "paper.background", paper.Background);
        return errors.Count == before;
    }

    private static bool CheckBand(List<FieldError> errors, string path, PrintHeaderFooter? band)
    {
        if (band is null)
        {
            return true;
        }

        var before = errors.Count;
        CheckNumber(errors, $"{path}.heightMm", band.HeightMm, 5, 100);
        if (band.BorderWidth is { } border)
        {
            CheckNumber(errors, $"{path}.borderWidth", border, 0, 3);
        }

        if (band.FontSize is { } size)
        {
            CheckNumber(errors, $"{path}.fontSize", size, 4, 72);
        }

        CheckColor(errors, $"{path}.background", band.Background);
        CheckColor(errors, $"{path}.borderColor", band.BorderColor);
        CheckColor(errors, $"{path}.color", band.Color);
        CheckMax(errors, $"{path}.left", band.Left, 200);
        CheckMax(errors, $"{path}.center", band.Center, 200);
        CheckMax(errors, $"{path}.right", band.Right, 200);
        return errors.Count == before;
    }

    private static void CheckElement(List<FieldError> errors, string path, PrintElementV2 element, PrintPaperV2 paper, PrintObjectDefinition printObject)
    {
        CheckNumber(errors, $"{path}.z", element.Z, 0, 10000);
        if (element.Type == PrintElementTypesV2.Line)
        {
            CheckLinePlacement(errors, path, element, paper);
        }
        else
        {
            CheckBoxPlacement(errors, path, element, paper);
        }

        CheckColor(errors, $"{path}.color", element.Color);
        CheckColor(errors, $"{path}.borderColor", element.BorderColor);
        CheckColor(errors, $"{path}.fill", element.Fill);
        CheckOption(errors, $"{path}.align", element.Align, PrintAligns.All);
        CheckOption(errors, $"{path}.lineStyle", element.LineStyle, PrintLineStyles.All);
        if (element.FontSize is { } size)
        {
            CheckNumber(errors, $"{path}.fontSize", size, 4, 72);
        }

        switch (element.Type)
        {
            case PrintElementTypesV2.Text:
                CheckRequiredText(errors, $"{path}.content", element.Content);
                CheckFormat(errors, path, element.Format, element.DateForm, element.Thousands, element.Uppercase, PrintFormats.ForText);
                break;
            case PrintElementTypesV2.QrCode:
                CheckRequiredText(errors, $"{path}.content", element.Content);
                break;
            case PrintElementTypesV2.Rect:
                CheckRange(errors, $"{path}.borderWidth", element.BorderWidth, 0, 20);
                CheckRange(errors, $"{path}.radius", element.Radius, 0, Math.Max(0, Math.Min(element.Width, element.Height) / 2));
                break;
            case PrintElementTypesV2.Line:
                CheckRange(errors, $"{path}.borderWidth", element.BorderWidth, 0.05, 20);
                break;
            case PrintElementTypesV2.Image:
                CheckImage(errors, path, element);
                break;
            case PrintElementTypesV2.StaticTable:
                CheckStaticTable(errors, path, element);
                break;
            case PrintElementTypesV2.DynamicTable:
                CheckDynamicTable(errors, path, element, printObject);
                break;
        }
    }

    private static void CheckBoxPlacement(List<FieldError> errors, string path, PrintElementV2 element, PrintPaperV2 paper)
    {
        var ok = CheckNumber(errors, $"{path}.x", element.X, 0, paper.WidthMm);
        ok &= CheckNumber(errors, $"{path}.y", element.Y, 0, paper.HeightMm);
        ok &= CheckNumber(errors, $"{path}.width", element.Width, 1, paper.WidthMm);
        // 动态列表的高度只是设计时占位，实际随行数向下延伸，不受页高限制
        var unbounded = element.Type == PrintElementTypesV2.DynamicTable;
        ok &= CheckNumber(errors, $"{path}.height", element.Height, 0.1, unbounded ? 10000 : paper.HeightMm);
        if (!ok)
        {
            return;
        }

        if (element.X + element.Width > paper.WidthMm + Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.width", "validation.max", Args("max", Math.Round(paper.WidthMm - element.X, 2))));
        }

        if (!unbounded && element.Y + element.Height > paper.HeightMm + Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.height", "validation.max", Args("max", Math.Round(paper.HeightMm - element.Y, 2))));
        }
    }

    private static void CheckLinePlacement(List<FieldError> errors, string path, PrintElementV2 element, PrintPaperV2 paper)
    {
        var points = new (string Name, double? Value, double Max)[]
        {
            ("x1", element.X1, paper.WidthMm), ("y1", element.Y1, paper.HeightMm),
            ("x2", element.X2, paper.WidthMm), ("y2", element.Y2, paper.HeightMm),
        };
        var ok = true;
        foreach (var (name, value, max) in points)
        {
            if (value is null)
            {
                errors.Add(FieldError.Validation($"{path}.{name}", "validation.required"));
                ok = false;
            }
            else
            {
                ok &= CheckNumber(errors, $"{path}.{name}", value.Value, 0, max);
            }
        }

        if (ok && Math.Abs(element.X1!.Value - element.X2!.Value) < Tolerance && Math.Abs(element.Y1!.Value - element.Y2!.Value) < Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.x2", "validation.option_invalid"));
        }
    }

    private static void CheckImage(List<FieldError> errors, string path, PrintElementV2 element)
    {
        switch (element.Source)
        {
            case PrintImageSources.Upload:
                if (element.AttachmentId is null || element.AttachmentId == Guid.Empty)
                {
                    errors.Add(FieldError.Validation($"{path}.attachmentId", "validation.required"));
                }

                break;
            case PrintImageSources.Url:
                if (string.IsNullOrWhiteSpace(element.Url))
                {
                    errors.Add(FieldError.Validation($"{path}.url", "validation.required"));
                }
                else if (element.Url.Length > 500 || !Uri.TryCreate(element.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                {
                    errors.Add(FieldError.Validation($"{path}.url", "validation.pattern"));
                }

                break;
            case PrintImageSources.Field:
                CheckKey(errors, $"{path}.field", element.Field);
                if (element.Index is { } index)
                {
                    CheckNumber(errors, $"{path}.index", index, 1, 100);
                }

                break;
            default:
                errors.Add(FieldError.Validation($"{path}.source", "validation.option_invalid"));
                break;
        }

        CheckRange(errors, $"{path}.opacity", element.Opacity, 0, 100);
    }

    private static void CheckStaticTable(List<FieldError> errors, string path, PrintElementV2 element)
    {
        CheckOption(errors, $"{path}.borderStyle", element.BorderStyle, PrintTableBorders.All);
        var rows = element.Rows ?? 0;
        var cols = element.Cols ?? 0;
        var sizeOk = CheckNumber(errors, $"{path}.rows", rows, 1, MaxTableRows);
        sizeOk &= CheckNumber(errors, $"{path}.cols", cols, 1, MaxColumns);
        if (!sizeOk)
        {
            return;
        }

        CheckSizes(errors, $"{path}.rowHeights", element.RowHeights, rows, element.Height);
        CheckSizes(errors, $"{path}.colWidths", element.ColWidths, cols, element.Width);
        if (element.Cells is null)
        {
            return;
        }

        if (element.Cells.Count != rows)
        {
            errors.Add(FieldError.Validation($"{path}.cells", "validation.option_invalid"));
            return;
        }

        for (var r = 0; r < rows; r++)
        {
            if (element.Cells[r].Count != cols)
            {
                errors.Add(FieldError.Validation($"{path}.cells[{r}]", "validation.option_invalid"));
                continue;
            }

            for (var c = 0; c < cols; c++)
            {
                var cell = element.Cells[r][c];
                var cellPath = $"{path}.cells[{r}][{c}]";
                CheckMax(errors, $"{cellPath}.content", cell.Content, MaxTextLength);
                CheckFormat(errors, cellPath, cell.Format, cell.DateForm, cell.Thousands, cell.Uppercase, PrintFormats.ForText);
                CheckOption(errors, $"{cellPath}.align", cell.Align, PrintAligns.All);
                CheckColor(errors, $"{cellPath}.color", cell.Color);
                if (cell.FontSize is { } size)
                {
                    CheckNumber(errors, $"{cellPath}.fontSize", size, 4, 72);
                }
            }
        }
    }

    private static void CheckSizes(List<FieldError> errors, string path, IReadOnlyList<double>? sizes, int count, double total)
    {
        if (sizes is null || sizes.Count != count)
        {
            errors.Add(FieldError.Validation(path, "validation.required"));
            return;
        }

        var ok = true;
        foreach (var size in sizes)
        {
            ok &= CheckNumber(errors, path, size, 1, 1000);
        }

        // 行高 / 列宽之和就是元素的高 / 宽；容差放宽到 0.5 毫米，避免设计器取整带来的误差
        if (ok && Math.Abs(sizes.Sum() - total) > 0.5)
        {
            errors.Add(FieldError.Validation(path, "validation.option_invalid"));
        }
    }

    private static void CheckDynamicTable(List<FieldError> errors, string path, PrintElementV2 element, PrintObjectDefinition printObject)
    {
        if (string.IsNullOrWhiteSpace(element.DataSource))
        {
            errors.Add(FieldError.Validation($"{path}.dataSource", "validation.required"));
        }
        else if (element.DataSource != PrintDataSources.Main && !printObject.Details.Any(detail => detail.Key == element.DataSource))
        {
            errors.Add(FieldError.Validation($"{path}.dataSource", "validation.option_invalid"));
        }

        CheckOption(errors, $"{path}.borderStyle", element.BorderStyle, PrintTableBorders.All);
        CheckRange(errors, $"{path}.rowHeight", element.RowHeight, 3, 50);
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
            CheckRequiredText(errors, $"{columnPath}.title", column.Title, 50);
            CheckRequiredText(errors, $"{columnPath}.content", column.Content);
            CheckFormat(errors, columnPath, column.Format, column.DateForm, column.Thousands, column.Uppercase, PrintFormats.ForColumn);
            if (column.Decimals is { } decimals)
            {
                if (column.Format != PrintFormats.Number)
                {
                    errors.Add(FieldError.Validation($"{columnPath}.decimals", "validation.option_invalid"));
                }
                else
                {
                    CheckNumber(errors, $"{columnPath}.decimals", decimals, 0, 6);
                }
            }

            if ((column.Subtotal == true || column.Total == true) && column.Format != PrintFormats.Number)
            {
                errors.Add(FieldError.Validation($"{columnPath}.format", "validation.option_invalid"));
            }

            CheckTextStyle(errors, $"{columnPath}.headerStyle", column.HeaderStyle);
            CheckTextStyle(errors, $"{columnPath}.rowStyle", column.RowStyle);
            if (column.Width is { } width && CheckNumber(errors, $"{columnPath}.width", width, 3, element.Width))
            {
                fixedWidth += width;
            }
        }

        var autoColumns = columns.Count(column => column.Width is null);
        if (fixedWidth + autoColumns > element.Width + Tolerance)
        {
            errors.Add(FieldError.Validation($"{path}.columns", "validation.max", Args("max", Math.Round(element.Width - autoColumns, 2))));
        }
    }

    private static void CheckTextStyle(List<FieldError> errors, string path, PrintTextStyle? style)
    {
        if (style is null)
        {
            return;
        }

        if (style.FontSize is { } size)
        {
            CheckNumber(errors, $"{path}.fontSize", size, 4, 72);
        }

        CheckOption(errors, $"{path}.align", style.Align, PrintAligns.All);
        CheckColor(errors, $"{path}.color", style.Color);
    }

    /// <summary>格式取值与配套选项：千分位与大写互斥；这两项只对数字格式有意义；日期形式只对日期格式有意义。</summary>
    private static void CheckFormat(List<FieldError> errors, string path, string? format, string? dateForm, bool? thousands, bool? uppercase, IReadOnlyList<string> allowed)
    {
        CheckOption(errors, $"{path}.format", format, allowed);
        if (dateForm is not null && (!PrintDateForms.All.Contains(dateForm) || format != PrintFormats.Date))
        {
            errors.Add(FieldError.Validation($"{path}.dateForm", "validation.option_invalid"));
        }

        if (thousands == true && uppercase == true)
        {
            errors.Add(FieldError.Validation($"{path}.uppercase", "validation.option_invalid"));
        }

        if ((thousands == true || uppercase == true) && format != PrintFormats.Number)
        {
            errors.Add(FieldError.Validation($"{path}.format", "validation.option_invalid"));
        }
    }

    private static void CheckFollow(List<FieldError> errors, string path, PrintElementV2 element, Dictionary<string, PrintElementV2> byId)
    {
        if (element.FollowId is null)
        {
            return;
        }

        if (element.Type is not (PrintElementTypesV2.QrCode or PrintElementTypesV2.Image)
            || element.FollowId == element.Id
            || !byId.TryGetValue(element.FollowId, out var target)
            || !_followTargets.Contains(target.Type))
        {
            errors.Add(FieldError.Validation($"{path}.followId", "validation.option_invalid"));
        }
    }

    private static void CheckRequiredText(List<FieldError> errors, string path, string? text, int max = MaxTextLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            errors.Add(FieldError.Validation(path, "validation.required"));
        }
        else if (text.Length > max)
        {
            errors.Add(FieldError.Validation(path, "validation.max_length", Args("max", max)));
        }
    }

    private static void CheckMax(List<FieldError> errors, string path, string? text, int max)
    {
        if (text is { } value && value.Length > max)
        {
            errors.Add(FieldError.Validation(path, "validation.max_length", Args("max", max)));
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

    private static void CheckOption(List<FieldError> errors, string path, string? value, IReadOnlyList<string> allowed)
    {
        if (value is not null && !allowed.Contains(value))
        {
            errors.Add(FieldError.Validation(path, "validation.option_invalid"));
        }
    }

    private static void CheckColor(List<FieldError> errors, string path, string? color)
    {
        if (color is not null && !ColorPattern().IsMatch(color))
        {
            errors.Add(FieldError.Validation(path, "validation.pattern"));
        }
    }

    private static void CheckRange(List<FieldError> errors, string path, double? value, double min, double max)
    {
        if (value is { } number)
        {
            CheckNumber(errors, path, number, min, max);
        }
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

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,39}(\\.[A-Za-z0-9_]{1,40}){0,3}$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex ColorPattern();
}
