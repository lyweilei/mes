using System.Data;
using MiniExcelLib;
using MiniExcelLib.Core.Attributes;
using MiniExcelLib.OpenXml;

namespace Platform.Kernel.ImportExport.Export;

/// <summary>
/// 用 MiniExcel 写 xlsx（ADR 0016 #1）：一个工作表，首行为表头并冻结，单元格一律为文本。
/// </summary>
public static class ListExcelWriter
{
    /// <summary>xlsx 的 MIME 类型。</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Excel 工作表名的长度上限。</summary>
    public const int MaxSheetNameLength = 31;

    /// <summary>列表像素宽度换算为 Excel 列宽（字符数）的除数：Excel 默认字体下一个字符约 7 像素。</summary>
    private const double PixelsPerCharacter = 7;

    /// <summary>没有像素宽度的列使用的列宽（字符数）。</summary>
    private const double DefaultWidth = 16;

    private static readonly char[] _invalidSheetNameChars = ['[', ']', ':', '*', '?', '/', '\\'];

    /// <summary>
    /// 写出 xlsx。<paramref name="rows"/> 的每一行与 <paramref name="columns"/> 一一对应。
    /// 用 <see cref="DataTable"/> 承载：列先于数据确定，没有数据行时也有表头。
    /// </summary>
    public static async Task WriteAsync(
        Stream stream,
        string sheetName,
        IReadOnlyList<ExportColumn> columns,
        IEnumerable<IReadOnlyList<string?>> rows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        using var table = new DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
        var dynamicColumns = new DynamicExcelColumn[columns.Count];
        for (var index = 0; index < columns.Count; index++)
        {
            // 列名用序号：字段键里的点号与同名表头都不影响写出；表头取 Caption
            var name = "c" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            table.Columns.Add(new DataColumn(name, typeof(string)) { Caption = columns[index].Header });
            dynamicColumns[index] = new DynamicExcelColumn(name)
            {
                Name = columns[index].Header,
                Index = index,
                Width = columns[index].WidthPx is { } width and > 0 ? Math.Round(width / PixelsPerCharacter, 1) : DefaultWidth,
            };
        }

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = new object?[columns.Count];
            for (var index = 0; index < columns.Count; index++)
            {
                values[index] = index < row.Count ? row[index] : null;
            }

            table.Rows.Add(values);
        }

        var configuration = new OpenXmlConfiguration
        {
            DynamicColumns = dynamicColumns,
            FreezeRowCount = 1,
            EnableAutoWidth = false,
        };

        await MiniExcelV2.Exporters.GetOpenXmlExporter()
            .ExportAsync(stream, table, printHeader: true, sheetName: SheetName(sheetName), configuration, progress: null, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>工作表名：去掉 Excel 不允许的字符，截断到 31 个字符；为空时用 <c>Sheet1</c>。</summary>
    public static string SheetName(string? title)
    {
        var cleaned = new string((title ?? string.Empty).Where(character => !_invalidSheetNameChars.Contains(character)).ToArray()).Trim().Trim('\'');
        if (cleaned.Length > MaxSheetNameLength)
        {
            cleaned = cleaned[..MaxSheetNameLength];
        }

        return cleaned.Length == 0 ? "Sheet1" : cleaned;
    }
}
