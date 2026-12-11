using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>已登记的业务对象。</summary>
/// <param name="Code">业务对象代码，如 <c>basedata.material</c>。</param>
public sealed record BusinessObjectDto(string Code);

/// <summary>可被自定义引用字段指向的业务对象。</summary>
public sealed record ReferenceTargetDto(string ObjectCode, string LookupUrl);

/// <summary>字段（预置或自定义）。属性同契约 §3.4 <c>FieldBase</c> 与 F-K01 字段属性。</summary>
public sealed record FieldDefinitionDto
{
    /// <summary>字段键：预置字段 camelCase；自定义字段 <c>ext.{编码}</c>。</summary>
    public required string Key { get; init; }

    public required FieldSource Source { get; init; }

    public required FieldType Type { get; init; }

    /// <summary>名称资源键（预置字段）。</summary>
    public string? LabelKey { get; init; }

    /// <summary>名称文本（自定义字段）。</summary>
    public string? Label { get; init; }

    public string? Help { get; init; }

    public IReadOnlyList<FieldOption>? Options { get; init; }

    public int? Scale { get; init; }

    public FieldRules? Rules { get; init; }

    /// <summary>引用字段指向的对象与候选项接口（契约 §3.4）。</summary>
    public ReferenceOptions? Reference { get; init; }

    /// <summary>附件字段的文件数、类型与大小限制（契约 §3.4）。</summary>
    public AttachmentOptions? Attachment { get; init; }

    public bool Required { get; init; }

    public bool Filterable { get; init; }

    public bool ListVisible { get; init; }

    public bool Exportable { get; init; }

    /// <summary>乐观并发版本，修改时原样带回；预置字段为 <see langword="null"/>。</summary>
    public uint? Version { get; init; }

    internal static FieldDefinitionDto From(ObjectField field, uint? version) => new()
    {
        Key = field.Key,
        Source = field.Source,
        Type = field.Type,
        LabelKey = field.LabelKey,
        Label = field.Label,
        Help = field.Help,
        Options = field.Options,
        Scale = field.Scale,
        Rules = field.Rules,
        Reference = field.Reference,
        Attachment = field.Attachment,
        Required = field.Required,
        Filterable = field.Filterable,
        ListVisible = field.ListVisible,
        Exportable = field.Exportable,
        Version = version,
    };
}

/// <summary>新增自定义字段。</summary>
public sealed record CreateCustomFieldRequest
{
    /// <summary>字段编码 <c>^[a-z][a-z0-9_]{0,39}$</c>，创建后不可改；同一对象内不可与现有或已删除的字段重复。</summary>
    public string? Code { get; init; }

    /// <summary>字段类型，创建后不可改。text / textarea / integer / decimal / date / datetime / select / multiSelect / switch / reference / attachment（计算字段暂不开放）。</summary>
    public FieldType? Type { get; init; }

    /// <summary>引用的业务对象代码，仅 <c>reference</c> 类型必填（如 <c>basedata.unit</c>），创建后不可改；可选对象见 <c>GET /api/kernel/reference-targets</c>。</summary>
    public string? ReferenceObject { get; init; }

    /// <summary>字段名称，至多 50 字。</summary>
    public string? Name { get; init; }

    /// <summary>帮助提示，至多 200 字。</summary>
    public string? Help { get; init; }

    public bool Required { get; init; }

    /// <summary>可在列表筛选（不设数量上限，F-K01 规则 3）。</summary>
    public bool Filterable { get; init; }

    public bool ListVisible { get; init; } = true;

    public bool Exportable { get; init; } = true;

    /// <summary>选项，select / multiSelect 必填；选项名称为文本（<c>label</c>）。</summary>
    public IReadOnlyList<FieldOption>? Options { get; init; }

    /// <summary>小数位数 0–6，仅 decimal。</summary>
    public int? Scale { get; init; }

    /// <summary>校验规则（契约 §4.3）。</summary>
    public FieldRules? Rules { get; init; }

    /// <summary>附件配置，仅 attachment：最多文件数（1–20）、允许的扩展名（小写带点）、单个文件上限 MB（1–200）；省略的项随附件对象默认值。</summary>
    public AttachmentOptions? Attachment { get; init; }
}

/// <summary>修改自定义字段（整体替换可变属性）。编码不可改；类型可省略，给出时必须与原类型一致。</summary>
public sealed record UpdateCustomFieldRequest
{
    /// <summary>读取时得到的版本，不一致返回 409。</summary>
    public uint? Version { get; init; }

    /// <summary>可省略；与原类型不同时返回 <c>kernel.field.type_immutable</c>。</summary>
    public FieldType? Type { get; init; }

    public string? Name { get; init; }

    public string? Help { get; init; }

    public bool Required { get; init; }

    public bool Filterable { get; init; }

    public bool ListVisible { get; init; } = true;

    public bool Exportable { get; init; } = true;

    /// <summary>原有选项不能删除，只能置 <c>disabled</c>。</summary>
    public IReadOnlyList<FieldOption>? Options { get; init; }

    public int? Scale { get; init; }

    public FieldRules? Rules { get; init; }

    /// <summary>附件配置，整体替换。</summary>
    public AttachmentOptions? Attachment { get; init; }
}
