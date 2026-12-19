using Platform.Kernel.Modularity;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>
/// 业务对象的字段清单：预置字段 + 当前租户未删除的自定义字段（BE-008）。
/// 表单 / 列表 Schema（BE-009 / BE-010）、筛选字段白名单、导入导出都从这里取字段，不自行读元数据表。
/// </summary>
/// <param name="ObjectCode">业务对象代码。</param>
/// <param name="Revision">元数据修订号（契约 §2 <c>revision</c>），字段有任何变化即改变；不透明字符串。</param>
/// <param name="Fields">字段，预置字段在前（按声明顺序），自定义字段在后（按创建顺序）。</param>
public sealed record ObjectFieldSet(string ObjectCode, string Revision, IReadOnlyList<ObjectField> Fields);

/// <summary>一个字段的完整定义，属性与契约 §3.4 <c>FieldBase</c> 及 F-K01 字段属性一一对应。</summary>
public sealed record ObjectField
{
    /// <summary>字段键（契约 §3.2）：预置字段 camelCase；自定义字段 <c>ext.{编码}</c>。</summary>
    public required string Key { get; init; }

    /// <summary>字段来源。</summary>
    public required FieldSource Source { get; init; }

    /// <summary>字段类型，创建后不可变更。</summary>
    public required FieldType Type { get; init; }

    /// <summary>名称资源键（预置字段）。</summary>
    public string? LabelKey { get; init; }

    /// <summary>名称文本（自定义字段名称，租户录入）。</summary>
    public string? Label { get; init; }

    /// <summary>帮助提示文本（自定义字段）。</summary>
    public string? Help { get; init; }

    /// <summary>选项，<c>select</c> / <c>multiSelect</c> 必有。</summary>
    public IReadOnlyList<FieldOption>? Options { get; init; }

    /// <summary>引用配置，<c>reference</c> 必有（目前只有预置字段，自定义引用字段随 BE-110）。</summary>
    public ReferenceOptions? Reference { get; init; }

    /// <summary>附件配置，仅 <c>attachment</c>（自定义字段，BE-110）；省略的项用附件对象的默认值。</summary>
    public AttachmentOptions? Attachment { get; init; }

    /// <summary>小数位数，仅 <c>decimal</c>。</summary>
    public int? Scale { get; init; }

    /// <summary>数量按计量单位舍入（契约 §3.5），仅预置的 <c>decimal</c> 字段。</summary>
    public QuantityOptions? Quantity { get; init; }

    /// <summary>校验规则。</summary>
    public FieldRules? Rules { get; init; }

    /// <summary>必填。</summary>
    public bool Required { get; init; }

    /// <summary>值必然非空但不标必填的预置字段（仅预置字段；见 <c>SystemFieldDefinition.NeverEmpty</c>）。运行时信息，不进入序列化与指纹。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeverEmpty { get; init; }

    /// <summary>由系统维护的只读字段（仅预置字段）：任何模式下表单里都只读，值由服务端写入。</summary>
    public bool SystemReadOnly { get; init; }

    /// <summary>创建后不可修改（仅预置字段）：编辑表单中只读（ADR 0014）。</summary>
    public bool Immutable { get; init; }

    /// <summary>当前用户只能查看、不能修改本字段（字段权限，F-K07）；由 <c>FieldAccessExtensions.Apply</c> 设置，不来自元数据。</summary>
    public bool ReadOnlyByPermission { get; init; }

    /// <summary>新建表单的内置默认值（仅预置字段，来自 <c>SystemFieldDefinition.DefaultValue</c>）；表单布局里的默认值优先。</summary>
    public System.Text.Json.JsonElement? DefaultValue { get; init; }

    /// <summary>可在列表筛选。</summary>
    public bool Filterable { get; init; }

    /// <summary>可在列表显示。</summary>
    public bool ListVisible { get; init; }

    /// <summary>可导入导出。</summary>
    public bool Exportable { get; init; }
}

/// <summary>按当前租户读取业务对象的字段清单。Scoped。</summary>
public interface IObjectFieldProvider
{
    /// <summary>读取字段清单；对象未登记时返回 <see langword="null"/>。每次都读最新定义：字段变更即时生效（F-K01 规则 4）。</summary>
    Task<ObjectFieldSet?> GetAsync(string objectCode, CancellationToken cancellationToken);
}

/// <summary>已登记的业务对象（来自各模块的 <see cref="IAppModule.BusinessObjects"/>）。Singleton。</summary>
public interface IBusinessObjectRegistry
{
    /// <summary>全部业务对象，按代码排序。</summary>
    IReadOnlyList<BusinessObjectDefinition> All { get; }

    /// <summary>按代码查找；未登记时返回 <see langword="null"/>。</summary>
    BusinessObjectDefinition? Find(string objectCode);
}

/// <summary>自定义字段的约定（契约 §3.2、docs/standards/06 §4）。</summary>
public static class CustomFields
{
    /// <summary>自定义字段键的前缀。</summary>
    public const string KeyPrefix = "ext.";

    /// <summary>业务表中存自定义字段值的列。</summary>
    public const string ColumnName = "ext";

    /// <summary>自定义字段键：<c>ext.{编码}</c>。</summary>
    public static string KeyOf(string code) => KeyPrefix + code;

    /// <summary>从字段键取自定义字段编码；不是自定义字段键时返回 <see langword="null"/>。</summary>
    public static string? CodeOf(string key) =>
        key is not null && key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? key[KeyPrefix.Length..] : null;
}
