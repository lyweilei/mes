using System.Globalization;
using System.Text;

namespace Platform.Kernel.TenantExport;

/// <summary>
/// 写 CSV（RFC 4180）：UTF-8 带 BOM（Excel 直接打开不乱码）、CRLF 换行，含逗号 / 引号 / 换行的单元格加引号。
/// 数据是租户自己的备份，原样输出，不改写以 <c>=</c> 开头的文本（改写会让备份失真）。
/// </summary>
internal sealed class CsvWriter(Stream stream) : IAsyncDisposable
{
    private readonly StreamWriter _writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true) { NewLine = "\r\n" };

    public async Task WriteRowAsync(IReadOnlyList<string> cells, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var line = new StringBuilder();
        for (var index = 0; index < cells.Count; index++)
        {
            if (index > 0)
            {
                line.Append(',');
            }

            line.Append(Escape(cells[index]));
        }

        await _writer.WriteLineAsync(line, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _writer.DisposeAsync();

    internal static string Escape(string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            return value;
        }

        return string.Create(CultureInfo.InvariantCulture, $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"");
    }
}
