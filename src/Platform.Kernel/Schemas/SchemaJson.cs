using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Kernel.Schemas;

/// <summary>Schema 契约的 JSON 序列化选项：camelCase、省略 null（契约 §1）。</summary>
public static class SchemaJson
{
    /// <summary>产出与读取契约载荷时使用的选项（只读）。</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            RespectNullableAnnotations = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
