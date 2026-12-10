using System.Text.Json.Nodes;

namespace BuildingBlocks.Metadata;

/// <summary>
/// 可扩展业务对象的实体（方案 §5「元数据 / 自定义字段」，ADR 0009）：自定义字段的值存在 <see cref="Ext"/> 中。
/// 实现它的租户实体由数据层自动映射为 <c>ext jsonb NOT NULL DEFAULT '{}'</c> 并建 GIN 索引 <c>gx_&lt;表&gt;_ext</c>（docs/standards/06 §4 §6）。
/// </summary>
/// <remarks>
/// 键为自定义字段编码（不带 <c>ext.</c> 前缀），值的 JSON 表示同契约 §3.1。删除的自定义字段的值保留在这里但不再展示（ADR 0009）。
/// 实现方式：<c>public JsonObject Ext { get; private set; } = [];</c>，由领域方法修改。
/// </remarks>
public interface IExtensible
{
    /// <summary>自定义字段值，列名 <c>ext</c>。</summary>
    JsonObject Ext { get; }
}
