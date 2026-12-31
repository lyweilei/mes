using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Platform.Kernel.Printing;

/// <summary>读出的版面：<see cref="V2"/> 为可用的 v2（原本就是 v2，或由 v1 升级而来）；升级不了的旧版模板 <see cref="V2"/> 为空，保留 <see cref="Legacy"/> 原样与 <see cref="Reason"/>。</summary>
internal sealed record PrintStoredLayout(PrintLayoutV2? V2, PrintLayout? Legacy, string? Reason)
{
    public bool IsLegacy => V2 is null;
}

/// <summary>模板表 <c>layout</c> 列（jsonb）的读写（ADR 0098）：新数据一律写 v2；旧数据（v1）读取时升级，升级不了的保留原样。</summary>
internal static class PrintLayoutDocument
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Serialize(PrintLayoutV2 layout) => JsonSerializer.Serialize(layout, _json);

    public static string Serialize(PrintLayout layout) => JsonSerializer.Serialize(layout, _json);

    public static JsonNode? ToNode(string layoutJson) => JsonNode.Parse(layoutJson);

    /// <summary>内容是 v2 吗（有 <c>version</c> 且为 2）。</summary>
    public static bool IsV2(JsonNode? node) =>
        node is JsonObject obj && obj["version"] is JsonValue value && value.TryGetValue<int>(out var version) && version == PrintLayoutV2.CurrentVersion;

    public static PrintLayoutV2? DeserializeV2(JsonNode? node)
    {
        try
        {
            return node?.Deserialize<PrintLayoutV2>(_json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static PrintStoredLayout Read(string layoutJson)
    {
        ArgumentNullException.ThrowIfNull(layoutJson);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(layoutJson);
        }
        catch (JsonException)
        {
            return new PrintStoredLayout(null, null, "json");
        }

        return Read(node);
    }

    public static PrintStoredLayout Read(JsonNode? node)
    {
        if (IsV2(node))
        {
            return DeserializeV2(node) is { } v2 ? new PrintStoredLayout(v2, null, null) : new PrintStoredLayout(null, null, "json");
        }

        PrintLayout? v1;
        try
        {
            v1 = node?.Deserialize<PrintLayout>(_json);
        }
        catch (JsonException)
        {
            v1 = null;
        }

        if (v1 is null)
        {
            return new PrintStoredLayout(null, null, "json");
        }

        var upgrade = PrintLayoutUpgrader.Upgrade(v1);
        return upgrade.Layout is { } layout ? new PrintStoredLayout(layout, null, null) : new PrintStoredLayout(null, v1, upgrade.Reason);
    }
}
