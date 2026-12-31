namespace Platform.Kernel.Printing;

/// <summary>
/// 设计器预览用的示例数据（v2）：版面里用到的每个字段，取前端给的示例值，没给的显示成 <c>[字段键]</c>（ASCII，二维码也能编码）；
/// 明细表没给示例行时生成三行。系统变量（<c>sys.*</c>）由渲染准备阶段注入，这里不生成。
/// </summary>
internal static class SampleData
{
    public const int DetailRows = 3;

    public static PrintRecord Build(
        PrintLayoutV2 layout,
        PrintObjectDefinition printObject,
        IReadOnlyDictionary<string, string?>? sampleValues = null,
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>? sampleDetails = null)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var detailKeys = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        void AddMain(string? content)
        {
            foreach (var key in Keys(content))
            {
                values[key] = sampleValues is not null && sampleValues.TryGetValue(key, out var given) ? given : $"[{key}]";
            }
        }

        void AddDetail(string source, string? content)
        {
            if (!detailKeys.TryGetValue(source, out var keys))
            {
                detailKeys[source] = keys = new HashSet<string>(StringComparer.Ordinal);
            }

            foreach (var key in Keys(content))
            {
                keys.Add(key);
            }
        }

        AddMain(layout.Header?.Left);
        AddMain(layout.Header?.Center);
        AddMain(layout.Header?.Right);
        AddMain(layout.Footer?.Left);
        AddMain(layout.Footer?.Center);
        AddMain(layout.Footer?.Right);
        foreach (var element in layout.Elements)
        {
            switch (element.Type)
            {
                case PrintElementTypesV2.Text or PrintElementTypesV2.QrCode:
                    AddMain(element.Content);
                    break;
                case PrintElementTypesV2.StaticTable:
                    foreach (var cell in (element.Cells ?? []).SelectMany(row => row))
                    {
                        AddMain(cell.Content);
                    }

                    break;
                case PrintElementTypesV2.DynamicTable when element.DataSource == PrintDataSources.Main:
                    foreach (var column in element.Columns ?? [])
                    {
                        AddMain(column.Content);
                    }

                    break;
                case PrintElementTypesV2.DynamicTable when element.DataSource is { } source && printObject.Details.Any(detail => detail.Key == source):
                    foreach (var column in element.Columns ?? [])
                    {
                        AddDetail(source, column.Content);
                    }

                    break;
            }
        }

        var details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal);
        foreach (var (source, keys) in detailKeys)
        {
            if (sampleDetails is not null && sampleDetails.TryGetValue(source, out var rows))
            {
                details[source] = rows;
                continue;
            }

            var sampleRow = keys.ToDictionary(key => key, key => (string?)$"[{key}]", StringComparer.Ordinal);
            details[source] = [.. Enumerable.Range(1, DetailRows).Select(_ => (IReadOnlyDictionary<string, string?>)sampleRow)];
        }

        return new PrintRecord(Guid.Empty, values) { Details = details };
    }

    private static IEnumerable<string> Keys(string? content) =>
        string.IsNullOrEmpty(content) ? [] : PrintText.Keys(content).Where(key => !key.StartsWith("sys.", StringComparison.Ordinal));
}
