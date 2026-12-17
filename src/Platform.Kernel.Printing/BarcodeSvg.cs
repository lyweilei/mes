using System.Globalization;
using System.Text;
using ZXing;
using ZXing.Common;
using ZXing.OneD;
using ZXing.QrCode;

namespace Platform.Kernel.Printing;

/// <summary>条码 / 二维码内容不能编码（空、或一维码含非 ASCII 字符）。</summary>
internal sealed class BarcodeContentException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// 用 ZXing.Net 把内容编码成矩阵，再生成矢量 SVG（QuestPDF 直接嵌入，放大不糊、不依赖图形库）。
/// 二维码用 UTF-8（中文可扫），一维码用 Code 128（只含 ASCII 可见字符）。
/// </summary>
internal static class BarcodeSvg
{
    /// <summary>二维码；返回 SVG，视口为正方形。</summary>
    public static string QrCode(string content)
    {
        EnsureContent(content);
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.CHARACTER_SET] = "UTF-8",
            [EncodeHintType.MARGIN] = 1,
            [EncodeHintType.ERROR_CORRECTION] = ZXing.QrCode.Internal.ErrorCorrectionLevel.M,
        };
        BitMatrix matrix;
        try
        {
            matrix = new QRCodeWriter().encode(content, BarcodeFormat.QR_CODE, 0, 0, hints);
        }
        catch (WriterException exception)
        {
            throw new BarcodeContentException("二维码内容过长，无法编码。", exception);
        }

        return ToSvg(matrix, rows: matrix.Height);
    }

    /// <summary>
    /// 一维码（Code 128）；返回 SVG。<paramref name="heightToWidth"/> 是印出时「条高 ÷ 码宽」：QuestPDF 嵌入 SVG 时按视口宽高比缩放，
    /// 所以视口高度按这个比例给出，条在整个视口高度上拉伸（各条宽度仍是整数模块的比例）。
    /// </summary>
    public static string Code128(string content, double heightToWidth)
    {
        EnsureContent(content);
        if (content.Any(character => character is < ' ' or > '~'))
        {
            throw new BarcodeContentException("Code 128 只能编码 ASCII 可见字符，含中文的内容请改用二维码。");
        }

        BitMatrix matrix;
        try
        {
            matrix = new Code128Writer().encode(content, BarcodeFormat.CODE_128, 0, 1, new Dictionary<EncodeHintType, object>());
        }
        catch (ArgumentException exception)
        {
            throw new BarcodeContentException("条码内容无法编码。", exception);
        }

        return ToSvg(matrix, rows: 1, stretchHeight: Math.Max(heightToWidth, 0.01) * matrix.Width);
    }

    private static void EnsureContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new BarcodeContentException("条码内容为空。");
        }
    }

    /// <summary>
    /// 每一行里连续的黑块合并成一个矩形（减小体积）；一维码只取第 0 行并拉伸到整个视口高度。
    /// 坐标是整数模块，<c>shape-rendering="crispEdges"</c> 避免相邻块之间出现缝隙。
    /// </summary>
    private static string ToSvg(BitMatrix matrix, int rows, double? stretchHeight = null)
    {
        var width = matrix.Width;
        var height = stretchHeight ?? rows;
        var builder = new StringBuilder(1024);
        builder.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} {height:0.###}\" preserveAspectRatio=\"none\" shape-rendering=\"crispEdges\">");
        builder.Append(CultureInfo.InvariantCulture, $"<rect width=\"{width}\" height=\"{height:0.###}\" fill=\"#fff\"/>");
        builder.Append("<path fill=\"#000\" d=\"");
        for (var y = 0; y < rows; y++)
        {
            var x = 0;
            while (x < width)
            {
                if (!matrix[x, y])
                {
                    x++;
                    continue;
                }

                var start = x;
                while (x < width && matrix[x, y])
                {
                    x++;
                }

                builder.Append(CultureInfo.InvariantCulture, $"M{start} {y}h{x - start}v{(stretchHeight is { } stretched ? stretched.ToString("0.###", CultureInfo.InvariantCulture) : "1")}h-{x - start}z");
            }
        }

        builder.Append("\"/></svg>");
        return builder.ToString();
    }
}
