namespace Platform.Kernel.Printing;

/// <summary>
/// 打印模板的版面（F-K08）：纸张 + 元素列表，以 JSON（camelCase）存入模板表，也是设计器与接口的传输格式。
/// 长度一律是毫米，坐标原点在所属区域（页眉 / 正文 / 页脚）的左上角。
/// </summary>
public sealed record PrintLayout
{
    public required PrintPaper Paper { get; init; }

    /// <summary>元素，按 <see cref="PrintElement.Band"/> 分属页眉、正文、页脚；同一区域内按列表顺序叠放（后者在上）。</summary>
    public required IReadOnlyList<PrintElement> Elements { get; init; }
}

/// <summary>纸张。标签纸用 <see cref="PrintPaperSizes.Custom"/> 自定义宽高。</summary>
public sealed record PrintPaper
{
    /// <summary><see cref="PrintPaperSizes"/> 之一。</summary>
    public required string Size { get; init; }

    /// <summary>自定义纸张的宽（毫米，纵向时的宽）；标准纸张忽略。</summary>
    public double? WidthMm { get; init; }

    /// <summary>自定义纸张的高（毫米，纵向时的高）；标准纸张忽略。</summary>
    public double? HeightMm { get; init; }

    /// <summary><see cref="PrintOrientations"/> 之一；省略为纵向。</summary>
    public string? Orientation { get; init; }

    /// <summary>页边距（毫米）；省略为 10。标签纸通常设为 0。</summary>
    public double? MarginMm { get; init; }

    /// <summary>页眉区高度（毫米）；省略或 0 为没有页眉。</summary>
    public double? HeaderHeightMm { get; init; }

    /// <summary>页脚区高度（毫米）；省略或 0 为没有页脚。</summary>
    public double? FooterHeightMm { get; init; }
}

public static class PrintPaperSizes
{
    public const string A3 = "A3";
    public const string A4 = "A4";
    public const string A5 = "A5";
    public const string A6 = "A6";
    public const string Custom = "custom";

    public static IReadOnlyList<string> All { get; } = [A3, A4, A5, A6, Custom];

    /// <summary>标准纸张的纵向尺寸（毫米）；自定义返回 <see langword="null"/>。</summary>
    public static (double Width, double Height)? StandardSize(string size) => size switch
    {
        A3 => (297, 420),
        A4 => (210, 297),
        A5 => (148, 210),
        A6 => (105, 148),
        _ => null,
    };
}

public static class PrintOrientations
{
    public const string Portrait = "portrait";
    public const string Landscape = "landscape";
}

/// <summary>元素所在区域。页眉与页脚每页重复；正文从页眉之下开始，明细表可跨页。</summary>
public static class PrintBands
{
    public const string Header = "header";
    public const string Body = "body";
    public const string Footer = "footer";

    public static IReadOnlyList<string> All { get; } = [Header, Body, Footer];
}

public static class PrintElementTypes
{
    /// <summary>静态文字，可含 <c>{{字段键}}</c> 占位符。</summary>
    public const string Text = "text";

    /// <summary>一个字段的值（可带前缀标签）。</summary>
    public const string Field = "field";

    /// <summary>明细表格：绑定明细表键，按列定义逐行打印，自动换页并在新页重复表头。</summary>
    public const string Table = "table";

    /// <summary>一维码（Code 128）或二维码（QR），内容由模板拼接字段。</summary>
    public const string Barcode = "barcode";

    /// <summary>图片（logo 等），内嵌在模板里。</summary>
    public const string Image = "image";

    /// <summary>横线 / 竖线 / 矩形框。</summary>
    public const string Line = "line";

    public static IReadOnlyList<string> All { get; } = [Text, Field, Table, Barcode, Image, Line];
}

public static class PrintBarcodeFormats
{
    public const string QrCode = "qrcode";
    public const string Code128 = "code128";

    public static IReadOnlyList<string> All { get; } = [QrCode, Code128];
}

public static class PrintAligns
{
    public const string Left = "left";
    public const string Center = "center";
    public const string Right = "right";

    public static IReadOnlyList<string> All { get; } = [Left, Center, Right];
}

/// <summary>版面里的一个元素。各类型用到的属性不同，用不到的省略；校验见 <c>PrintLayoutValidator</c>。</summary>
public sealed record PrintElement
{
    /// <summary>元素 ID，模板内唯一（设计器生成）。</summary>
    public required string Id { get; init; }

    /// <summary><see cref="PrintElementTypes"/> 之一。</summary>
    public required string Type { get; init; }

    /// <summary><see cref="PrintBands"/> 之一。</summary>
    public required string Band { get; init; }

    public required double X { get; init; }

    public required double Y { get; init; }

    public required double Width { get; init; }

    /// <summary>高度；表格只用作首屏占位，实际高度由行数决定（可省略）。</summary>
    public double? Height { get; init; }

    /// <summary>文字内容（<c>text</c>）：可含 <c>{{字段键}}</c>；<c>barcode</c> 的内容模板同理。</summary>
    public string? Text { get; init; }

    /// <summary>字段键（<c>field</c>）。</summary>
    public string? FieldKey { get; init; }

    /// <summary>字段前缀标签（<c>field</c>），如「物料编码：」；设计器按字段显示名生成，是文本不是资源键（印出的是纸面内容）。</summary>
    public string? Label { get; init; }

    /// <summary>字号（磅）；省略为 10。</summary>
    public double? FontSize { get; init; }

    public bool? Bold { get; init; }

    /// <summary><see cref="PrintAligns"/> 之一；省略为居左。</summary>
    public string? Align { get; init; }

    /// <summary>条码格式（<c>barcode</c>），<see cref="PrintBarcodeFormats"/> 之一。</summary>
    public string? BarcodeFormat { get; init; }

    /// <summary>一维码下方是否印出内容文字。</summary>
    public bool? ShowText { get; init; }

    /// <summary>图片内容（<c>image</c>）：<c>data:image/png;base64,…</c> 或 jpeg。</summary>
    public string? ImageData { get; init; }

    /// <summary>明细表键（<c>table</c>）。</summary>
    public string? DetailKey { get; init; }

    /// <summary>表格列（<c>table</c>）。</summary>
    public IReadOnlyList<PrintTableColumn>? Columns { get; init; }

    /// <summary>表格行高（毫米）；省略为 7。</summary>
    public double? RowHeight { get; init; }

    /// <summary>线型（<c>line</c>）：<c>horizontal</c> / <c>vertical</c> / <c>rect</c>；省略为横线。</summary>
    public string? Shape { get; init; }
}

/// <summary>表格的一列。</summary>
public sealed record PrintTableColumn
{
    /// <summary>表头文字（纸面内容）。</summary>
    public required string Title { get; init; }

    /// <summary>明细行里的列键。</summary>
    public required string FieldKey { get; init; }

    /// <summary>列宽（毫米）；省略的列平分剩余宽度。</summary>
    public double? Width { get; init; }

    public string? Align { get; init; }
}
