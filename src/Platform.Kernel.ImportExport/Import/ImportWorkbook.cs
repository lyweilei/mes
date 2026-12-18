using System.Data;
using System.Globalization;
using MiniExcelLib;
using MiniExcelLib.OpenXml;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>从 xlsx 读出的一行：行号（表头为第 1 行）与按列顺序的单元格值。</summary>
internal sealed record RawRow(int Number, object?[] Cells);

/// <summary>要写出的工作表：表头与各行文本（单元格一律为文本，ADR 0016 #7）。</summary>
internal sealed record WorkbookSheet(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string?>> Rows);

/// <summary>用 MiniExcel 读写导入用的 xlsx（ADR 0016 #1、ADR 0071 #4）。</summary>
internal static class ImportWorkbook
{
    /// <summary>工作表名，按文件中的顺序。</summary>
    public static IReadOnlyList<string> SheetNames(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var stream = new MemoryStream(content, writable: false);
        return MiniExcelV2.Importers.GetOpenXmlImporter().GetSheetNames(stream, leaveOpen: false);
    }

    /// <summary>读一个工作表的全部行（含表头行与空行，行号与 Excel 一致）。</summary>
    public static List<RawRow> ReadSheet(byte[] content, string sheetName)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(sheetName);

        using var stream = new MemoryStream(content, writable: false);
        var rows = new List<RawRow>();
        var number = 0;
        foreach (var row in MiniExcelV2.Importers.GetOpenXmlImporter()
            .Query(stream, false, sheetName, "A1", (OpenXmlConfiguration)null!, false)
            .Cast<IDictionary<string, object?>>())
        {
            number++;
            var width = row.Keys.Select(ColumnIndex).DefaultIfEmpty(-1).Max() + 1;
            var cells = new object?[width];
            foreach (var (key, value) in row)
            {
                cells[ColumnIndex(key)] = value;
            }

            rows.Add(new RawRow(number, cells));
        }

        return rows;
    }

    /// <summary>写出 xlsx：每个工作表首行为表头；同一工作表内重名的表头自动加序号（DataTable 的列名不能重复）。</summary>
    public static async Task WriteAsync(Stream stream, IReadOnlyList<WorkbookSheet> sheets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(sheets);

        var tables = new Dictionary<string, object>(StringComparer.Ordinal);
        try
        {
            foreach (var sheet in sheets)
            {
                var table = new DataTable(sheet.Name) { Locale = CultureInfo.InvariantCulture };
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var header in sheet.Headers)
                {
                    var name = string.IsNullOrEmpty(header) ? " " : header;
                    for (var index = 2; !names.Add(name); index++)
                    {
                        name = $"{header}_{index.ToString(CultureInfo.InvariantCulture)}";
                    }

                    table.Columns.Add(new DataColumn(name, typeof(string)));
                }

                foreach (var row in sheet.Rows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var values = new object?[table.Columns.Count];
                    for (var index = 0; index < values.Length; index++)
                    {
                        values[index] = index < row.Count ? row[index] : null;
                    }

                    table.Rows.Add(values);
                }

                tables[sheet.Name] = table;
            }

            var configuration = new OpenXmlConfiguration { FreezeRowCount = 1, EnableAutoWidth = false };
            await MiniExcelV2.Exporters.GetOpenXmlExporter()
                .ExportAsync(stream, tables, printHeader: true, sheetName: "Sheet1", configuration, progress: null, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            foreach (var table in tables.Values.OfType<DataTable>())
            {
                table.Dispose();
            }
        }
    }

    /// <summary>列字母（A、B、…、AA）→ 从 0 起的列序号。</summary>
    internal static int ColumnIndex(string letters)
    {
        var index = 0;
        foreach (var character in letters.ToUpperInvariant())
        {
            index = (index * 26) + (character - 'A' + 1);
        }

        return index - 1;
    }
}
