using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Schemas;

/// <summary>读取 docs/contracts/samples 下的契约样例（构建时复制到输出目录 ContractSamples/）。</summary>
internal static class ContractSamples
{
    /// <summary>严格模式：样例里出现 C# 类型没有的属性即失败，防止两端类型漂移。</summary>
    public static JsonSerializerOptions StrictOptions { get; } = new(SchemaJson.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static string ReadText(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContractSamples", fileName));

    public static JsonNode ReadNode(string fileName) =>
        JsonNode.Parse(ReadText(fileName)) ?? throw new InvalidOperationException($"样例 {fileName} 为空");

    public static T Read<T>(string fileName) =>
        JsonSerializer.Deserialize<T>(ReadText(fileName), StrictOptions)
        ?? throw new InvalidOperationException($"样例 {fileName} 为空");

    public static FormSchema MaterialForm => Read<FormSchema>("material.form.json");

    public static ListSchema MaterialList => Read<ListSchema>("material.list.json");
}
