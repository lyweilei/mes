using System.Text.Json;

namespace Platform.Kernel.Forms;

/// <summary>记录值的读取（契约 §3.2、§6）：字段键同时是值路径，自定义字段 <c>ext.{编码}</c> 位于 <c>values.ext</c> 下。</summary>
public static class RecordValues
{
    /// <summary>按字段键取值；路径上任一层不存在（或不是对象）时返回 <see langword="null"/>（等同 JSON null，契约 §1）。</summary>
    public static JsonElement? Get(IReadOnlyDictionary<string, JsonElement> values, string key)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(key);

        var segments = key.Split('.');
        if (!values.TryGetValue(segments[0], out var current))
        {
            return null;
        }

        foreach (var segment in segments.Skip(1))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return null;
            }
        }

        return current;
    }
}
