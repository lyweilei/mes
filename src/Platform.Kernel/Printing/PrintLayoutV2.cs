namespace Platform.Kernel.Printing;

/// <summary>
/// 打印版面 v2（ADR 0098）：纸张 + 页眉页脚 + 九种组件。JSON（camelCase）存入模板表，也是设计器与接口的传输格式。
/// 长度一律是毫米；元素坐标原点在<b>纸张左上角</b>（页边距只是设计时的参考线与自动排版的边界，不影响坐标）。
/// 页眉页脚各占纸张顶部 / 底部的固定高度，正文区在两者之间；动态列表在正文区内分页。
/// </summary>
public sealed record PrintLayoutV2
{
    /// <summary>当前版面版本。</summary>
    public const int CurrentVersion = 2;

    /// <summary>版面版本，固定为 <see cref="CurrentVersion"/>。</summary>
    public int Version { get; init; } = CurrentVersion;

    public required PrintPaperV2 Paper { get; init; }

    /// <summary><see cref="PrintModes"/> 之一；省略为默认模式。</summary>
    public string? Mode { get; init; }

    /// <summary>页眉；省略为没有。</summary>
    public PrintHeaderFooter? Header { get; init; }

    /// <summary>页脚；省略为没有。</summary>
    public PrintHeaderFooter? Footer { get; init; }

    /// <summary>元素，按 <see cref="PrintElementV2.Z"/> 从低到高叠放（同层按列表顺序）。</summary>
    public required IReadOnlyList<PrintElementV2> Elements { get; init; }
}

/// <summary>打印模式。</summary>
public static class PrintModes
{
    /// <summary>一条记录一份。</summary>
    public const string Default = "default";

    /// <summary>多图模式：图片字段含多个文件时，每条数据按文件数量分页展开。</summary>
    public const string MultiImage = "multiImage";

    public static IReadOnlyList<string> All { get; } = [Default, MultiImage];
}

/// <summary>纸张（v2）。<see cref="WidthMm"/> / <see cref="HeightMm"/> 是最终宽高（横向已互换），<see cref="Orientation"/> 只作显示。</summary>
public sealed record PrintPaperV2
{
    /// <summary><see cref="PrintPaperPresets"/> 之一。</summary>
    public required string Size { get; init; }

    public required double WidthMm { get; init; }

    public required double HeightMm { get; init; }

    /// <summary><see cref="PrintOrientations"/> 之一；省略为纵向。</summary>
    public string? Orientation { get; init; }

    /// <summary>页边距（毫米）；省略为四边 10。</summary>
    public PrintMargin? Margin { get; init; }

    /// <summary>纸张背景色，<c>#RRGGBB</c>；省略为白色。</summary>
    public string? Background { get; init; }
}

/// <summary>页边距（毫米）。</summary>
public sealed record PrintMargin(double Top, double Bottom, double Left, double Right)
{
    /// <summary>省略时的默认边距。</summary>
    public static PrintMargin Default { get; } = new(10, 10, 10, 10);
}

/// <summary>纸张预设（宽 × 高，纵向，毫米）。</summary>
public static class PrintPaperPresets
{
    public const string A4 = "A4";
    public const string Third = "third";
    public const string Half = "half";
    public const string Label30x40 = "30x40";
    public const string Label80x60 = "80x60";
    public const string Label60x40 = "60x40";
    public const string Label70x40 = "70x40";
    public const string Custom = "custom";

    public static IReadOnlyList<string> All { get; } = [A4, Third, Half, Label30x40, Label80x60, Label60x40, Label70x40, Custom];

    /// <summary>预设的纵向尺寸；自定义返回 <see langword="null"/>。</summary>
    public static (double Width, double Height)? Standard(string size) => size switch
    {
        A4 => (210, 297),
        Third => (241, 93),
        Half => (241, 140),
        Label30x40 => (30, 40),
        Label80x60 => (80, 60),
        Label60x40 => (60, 40),
        Label70x40 => (70, 40),
        _ => null,
    };
}

/// <summary>页眉 / 页脚：固定在纸张顶部 / 底部，左中右三块各占三分之一，占用版面。页眉边框为底边线，页脚边框为顶边线。</summary>
public sealed record PrintHeaderFooter
{
    /// <summary>高度（毫米），默认 15。</summary>
    public double HeightMm { get; init; } = 15;

    public string? Background { get; init; }

    /// <summary>边框粗细（毫米），0 为无，上限 3。</summary>
    public double? BorderWidth { get; init; }

    public string? BorderColor { get; init; }

    /// <summary>左块内容，可含 <c>{{字段键}}</c>（仅主表字段与系统变量）。</summary>
    public string? Left { get; init; }

    public string? Center { get; init; }

    public string? Right { get; init; }

    /// <summary>字号（磅），三块共用；默认 10。</summary>
    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    public string? Color { get; init; }
}

/// <summary>v2 元素类型：九种组件里页眉页脚不是元素，其余七种。</summary>
public static class PrintElementTypesV2
{
    public const string Text = "text";
    public const string QrCode = "qrcode";
    public const string Line = "line";
    public const string Image = "image";
    public const string Rect = "rect";
    public const string StaticTable = "staticTable";
    public const string DynamicTable = "dynamicTable";

    public static IReadOnlyList<string> All { get; } = [Text, QrCode, Line, Image, Rect, StaticTable, DynamicTable];
}

/// <summary>内容格式。</summary>
public static class PrintFormats
{
    public const string Default = "default";
    public const string Number = "number";
    public const string Date = "date";
    public const string QrCode = "qrcode";
    public const string Image = "image";

    /// <summary>文本、静态表格单元格可用。</summary>
    public static IReadOnlyList<string> ForText { get; } = [Default, Number, Date, QrCode];

    /// <summary>动态列表的列可用。</summary>
    public static IReadOnlyList<string> ForColumn { get; } = [Default, Number, Date, QrCode, Image];
}

/// <summary>日期展示形式（按租户工厂时区）。</summary>
public static class PrintDateForms
{
    public static IReadOnlyList<string> All { get; } =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd",
        "yyyy年MM月dd日",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm",
        "MM-dd HH:mm",
        "HH:mm:ss",
        "HH:mm",
    ];
}

/// <summary>线型。</summary>
public static class PrintLineStyles
{
    public const string Solid = "solid";
    public const string Dashed = "dashed";
    public const string Dotted = "dotted";

    public static IReadOnlyList<string> All { get; } = [Solid, Dashed, Dotted];
}

/// <summary>图片来源。</summary>
public static class PrintImageSources
{
    /// <summary>上传到内核附件服务的文件。</summary>
    public const string Upload = "upload";

    /// <summary>地址，由后端拉取（仅 http / https）。</summary>
    public const string Url = "url";

    /// <summary>图片类型字段（含系统变量工厂 Logo）。</summary>
    public const string Field = "field";

    public static IReadOnlyList<string> All { get; } = [Upload, Url, Field];
}

/// <summary>静态表格边框样式。</summary>
public static class PrintTableBorders
{
    public const string Default = "default";
    public const string Light = "light";
    public const string None = "none";

    public static IReadOnlyList<string> All { get; } = [Default, Light, None];
}

/// <summary>版面里的一个元素（v2）。各类型用到的属性不同，用不到的省略；校验见 <c>PrintLayoutV2Validator</c>。</summary>
public sealed record PrintElementV2
{
    /// <summary>元素 ID，模板内唯一（设计器生成）。</summary>
    public required string Id { get; init; }

    /// <summary><see cref="PrintElementTypesV2"/> 之一。</summary>
    public required string Type { get; init; }

    /// <summary>左上角位置（毫米，相对纸张左上角）。线条不用，见 <see cref="X1"/> 等。</summary>
    public double X { get; init; }

    public double Y { get; init; }

    /// <summary>宽高（毫米）。线条不用；动态列表的高度只作设计时占位，实际由行数决定。</summary>
    public double Width { get; init; }

    public double Height { get; init; }

    /// <summary>线条的两个端点（毫米）。</summary>
    public double? X1 { get; init; }

    public double? Y1 { get; init; }

    public double? X2 { get; init; }

    public double? Y2 { get; init; }

    /// <summary>层级，越大越靠上。</summary>
    public int Z { get; init; }

    /// <summary>设计时锁定，渲染忽略。</summary>
    public bool? Locked { get; init; }

    /// <summary>每页重复；不勾选的固定元素只印在第一页。</summary>
    public bool? RepeatEveryPage { get; init; }

    /// <summary>位置跟随的目标元素 ID（仅二维码、图片，设计时使用，渲染忽略）。</summary>
    public string? FollowId { get; init; }

    // ---- 文本 / 二维码 ----

    /// <summary>内容，可含 <c>{{字段键}}</c> 占位符；二维码的内容同理。</summary>
    public string? Content { get; init; }

    /// <summary><see cref="PrintFormats.ForText"/> 之一；省略为默认。</summary>
    public string? Format { get; init; }

    /// <summary>日期展示形式，<see cref="PrintDateForms"/> 之一；省略为 <c>yyyy-MM-dd</c>。</summary>
    public string? DateForm { get; init; }

    public bool? Thousands { get; init; }

    /// <summary>中文大写金额（仅金额类字段，与千分位互斥）。</summary>
    public bool? Uppercase { get; init; }

    /// <summary>文本内容渲染为二维码。</summary>
    public bool? AsQr { get; init; }

    /// <summary>字号（磅）；省略为 12。</summary>
    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Underline { get; init; }

    /// <summary><see cref="PrintAligns"/> 之一；省略为居左。</summary>
    public string? Align { get; init; }

    /// <summary>文字颜色，<c>#RRGGBB</c>。</summary>
    public string? Color { get; init; }

    // ---- 线条 / 矩形 ----

    /// <summary>边框粗细（毫米）：线条默认 0.4、矩形默认 0.5。</summary>
    public double? BorderWidth { get; init; }

    public string? BorderColor { get; init; }

    /// <summary><see cref="PrintLineStyles"/> 之一；省略为实线。</summary>
    public string? LineStyle { get; init; }

    /// <summary>矩形填充色；省略为无填充。</summary>
    public string? Fill { get; init; }

    /// <summary>矩形圆角（毫米）。</summary>
    public double? Radius { get; init; }

    // ---- 图片 ----

    /// <summary><see cref="PrintImageSources"/> 之一。</summary>
    public string? Source { get; init; }

    /// <summary>上传来源的附件 ID。</summary>
    public Guid? AttachmentId { get; init; }

    /// <summary>地址来源的 URL（http / https）。</summary>
    public string? Url { get; init; }

    /// <summary>字段来源的字段键。</summary>
    public string? Field { get; init; }

    /// <summary>字段含多张图片时取第几张（从 1 起）；省略为 1。多图模式下失效。</summary>
    public int? Index { get; init; }

    /// <summary>透明度 0–100，默认 100。</summary>
    public double? Opacity { get; init; }

    /// <summary>保持比例：图片在框内等比缩放、留白。省略为是。</summary>
    public bool? KeepRatio { get; init; }

    // ---- 静态表格 ----

    public int? Rows { get; init; }

    public int? Cols { get; init; }

    /// <summary>行高（毫米），长度等于 <see cref="Rows"/>。</summary>
    public IReadOnlyList<double>? RowHeights { get; init; }

    /// <summary>列宽（毫米），长度等于 <see cref="Cols"/>。</summary>
    public IReadOnlyList<double>? ColWidths { get; init; }

    /// <summary><see cref="PrintTableBorders"/> 之一；省略为默认。</summary>
    public string? BorderStyle { get; init; }

    /// <summary>单元格，<c>[行][列]</c>。</summary>
    public IReadOnlyList<IReadOnlyList<PrintCell>>? Cells { get; init; }

    // ---- 动态列表 ----

    /// <summary>数据源：<see cref="PrintDataSources.Main"/>（主表，一行）或明细表键。</summary>
    public string? DataSource { get; init; }

    public IReadOnlyList<PrintColumn>? Columns { get; init; }

    public bool? ShowHeader { get; init; }

    public bool? ShowIndex { get; init; }

    /// <summary>自适应行高：按内容折行撑高；否则固定 <see cref="RowHeight"/>。</summary>
    public bool? AutoRowHeight { get; init; }

    /// <summary>行高（毫米）；省略为 7。</summary>
    public double? RowHeight { get; init; }
}

/// <summary>动态列表的数据源取值。</summary>
public static class PrintDataSources
{
    /// <summary>主表（只有一行）。</summary>
    public const string Main = "main";
}

/// <summary>静态表格的一个单元格。</summary>
public sealed record PrintCell
{
    public string? Content { get; init; }

    public string? Format { get; init; }

    public string? DateForm { get; init; }

    public bool? Thousands { get; init; }

    public bool? Uppercase { get; init; }

    public string? Align { get; init; }

    /// <summary>字号（磅）；省略为 14。</summary>
    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    public string? Color { get; init; }
}

/// <summary>动态列表的列的文字样式。</summary>
public sealed record PrintTextStyle
{
    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    public string? Align { get; init; }

    public string? Color { get; init; }
}

/// <summary>动态列表的一列。</summary>
public sealed record PrintColumn
{
    /// <summary>列名（表头文字）。</summary>
    public required string Title { get; init; }

    /// <summary>内容：手输或含 <c>{{明细列键}}</c> 占位符。</summary>
    public string? Content { get; init; }

    /// <summary><see cref="PrintFormats.ForColumn"/> 之一。</summary>
    public string? Format { get; init; }

    public string? DateForm { get; init; }

    /// <summary>小数位数；省略为按字符串原样。</summary>
    public int? Decimals { get; init; }

    public bool? Thousands { get; init; }

    public bool? Uppercase { get; init; }

    /// <summary>显示小计（每页）。</summary>
    public bool? Subtotal { get; init; }

    /// <summary>显示合计（仅最后一页）。</summary>
    public bool? Total { get; init; }

    /// <summary>列宽（毫米）；省略的列平分剩余宽度。</summary>
    public double? Width { get; init; }

    /// <summary>表头样式；字号默认 14、默认加粗。</summary>
    public PrintTextStyle? HeaderStyle { get; init; }

    /// <summary>明细行样式；字号默认 12、默认常规。</summary>
    public PrintTextStyle? RowStyle { get; init; }
}
