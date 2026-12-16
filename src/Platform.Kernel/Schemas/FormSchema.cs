using System.Text.Json;

namespace Platform.Kernel.Schemas;

/// <summary>
/// 表单 Schema（契约 §4）：按当前用户解析后的结果，已选定表单、已应用字段权限。
/// 前端据此渲染，后端保存时据此校验。
/// </summary>
public sealed record FormSchema
{
    /// <summary>契约版本，见 <see cref="SchemaContract.Version"/>。</summary>
    public required string SchemaVersion { get; init; }

    /// <summary>业务对象代码，如 <c>basedata.material</c>。</summary>
    public required string ObjectCode { get; init; }

    /// <summary>按角色选定的表单代码。</summary>
    public required string FormCode { get; init; }

    /// <summary>表单模式。</summary>
    public required FormMode Mode { get; init; }

    /// <summary>元数据修订号（不透明），用于前端缓存。</summary>
    public required string Revision { get; init; }

    /// <summary>分组未指定列数时的默认列数，1–4。</summary>
    public required int Columns { get; init; }

    /// <summary>字段；顺序无意义，布局由 <see cref="Groups"/> 决定。</summary>
    public required IReadOnlyList<FormFieldSchema> Fields { get; init; }

    /// <summary>分组，按顺序自上而下展示；每个字段恰好属于一个分组。</summary>
    public required IReadOnlyList<FormGroup> Groups { get; init; }

    /// <summary>明细子表（契约 §4.4）。</summary>
    public IReadOnlyList<FormDetail>? Details { get; init; }
}

/// <summary>表单字段（契约 §4.1）。</summary>
public sealed record FormFieldSchema : FieldBase
{
    /// <summary>必填。省略为 false。</summary>
    public bool? Required { get; init; }

    /// <summary>只读。省略为 false。</summary>
    public bool? Readonly { get; init; }

    /// <summary>布局隐藏：不渲染但照常回显与提交。省略为 false。角色不可见的字段不下发，而不是置为隐藏。</summary>
    public bool? Hidden { get; init; }

    /// <summary>在分组栅格中占几列。省略为 1。</summary>
    public int? Span { get; init; }

    /// <summary>默认值，类型同字段值：表头字段仅新建时填入，子表列在新增行时填入。</summary>
    public JsonElement? DefaultValue { get; init; }

    /// <summary>校验规则。</summary>
    public FieldRules? Rules { get; init; }

    /// <summary>列宽（像素），仅子表列有意义（契约 §4.1，1.1）。</summary>
    public int? Width { get; init; }
}

/// <summary>表单分组（契约 §4.2）。</summary>
public sealed record FormGroup
{
    /// <summary>分组代码，表单内唯一，小写下划线。</summary>
    public required string Code { get; init; }

    /// <summary>标题资源键。</summary>
    public string? TitleKey { get; init; }

    /// <summary>标题文本，非空时优先。</summary>
    public string? Title { get; init; }

    /// <summary>列数 1–4，省略取表单级 <see cref="FormSchema.Columns"/>。</summary>
    public int? Columns { get; init; }

    /// <summary>组内字段键，按顺序排布。</summary>
    public required IReadOnlyList<string> Fields { get; init; }
}

/// <summary>明细子表（契约 §4.4，决策见 ADR 0057）。</summary>
public sealed record FormDetail
{
    /// <summary>子表在记录数据中的路径，如 <c>lines</c>。</summary>
    public required string Key { get; init; }

    /// <summary>明细行对应的业务对象代码，如 <c>basedata.bom_line</c>；行的自定义字段与字段权限按它配置。</summary>
    public required string ObjectCode { get; init; }

    /// <summary>标题资源键。</summary>
    public string? TitleKey { get; init; }

    /// <summary>标题文本，非空时优先。</summary>
    public string? Title { get; init; }

    /// <summary>子表的列，按显示顺序。</summary>
    public required IReadOnlyList<FormFieldSchema> Fields { get; init; }

    /// <summary>最少行数。</summary>
    public int? MinRows { get; init; }

    /// <summary>最多行数；省略即不限行数。</summary>
    public int? MaxRows { get; init; }

    /// <summary>整个子表只读。省略为 false。</summary>
    public bool? Readonly { get; init; }

    /// <summary>渲染方式（契约 §4.4，1.2）；省略即 <see cref="DetailLayout.Table"/>。</summary>
    public DetailLayout? Layout { get; init; }

    /// <summary><see cref="DetailLayout.Picker"/> 时必填：本子表中 <c>reference</c> 列的键；选择器子表的 <see cref="Fields"/> 只能有这一列。</summary>
    public string? PickerColumn { get; init; }
}
