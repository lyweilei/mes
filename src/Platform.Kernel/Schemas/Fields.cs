using System.Text.Json.Serialization;

namespace Platform.Kernel.Schemas;

/// <summary>
/// 表单与列表共用的字段描述（契约 §3.4）。
/// 可选属性一律可空：<see langword="null"/> 即「省略」，按契约中的默认值理解。
/// </summary>
public abstract record FieldBase
{
    /// <summary>字段键，同时是值路径：预置字段 camelCase，自定义字段 <c>ext.{编码}</c>。</summary>
    public required string Key { get; init; }

    /// <summary>字段类型。</summary>
    public required FieldType Type { get; init; }

    /// <summary>字段来源。</summary>
    public required FieldSource Source { get; init; }

    /// <summary>名称资源键（预置字段）。与 <see cref="Label"/> 至少有一个。</summary>
    public string? LabelKey { get; init; }

    /// <summary>名称文本（自定义字段名称、租户对预置字段的改名），非空时优先于 <see cref="LabelKey"/>。</summary>
    public string? Label { get; init; }

    /// <summary>帮助提示资源键。</summary>
    public string? HelpKey { get; init; }

    /// <summary>帮助提示文本，非空时优先于 <see cref="HelpKey"/>。</summary>
    public string? Help { get; init; }

    /// <summary>选项，<c>select</c> / <c>multiSelect</c> 必有。</summary>
    public IReadOnlyList<FieldOption>? Options { get; init; }

    /// <summary>引用配置，<c>reference</c> 必有。</summary>
    public ReferenceOptions? Reference { get; init; }

    /// <summary>附件配置，仅 <c>attachment</c>。</summary>
    public AttachmentOptions? Attachment { get; init; }

    /// <summary>计算字段配置，<c>formula</c> 必有。</summary>
    public FormulaOptions? Formula { get; init; }

    /// <summary>小数位数 0–6，仅 <c>decimal</c> 与结果为 decimal 的 <c>formula</c>；省略按 6 位。</summary>
    public int? Scale { get; init; }

    /// <summary>参与运算符矩阵与值校验的有效类型：计算字段取其结果类型。</summary>
    [JsonIgnore]
    public FieldType EffectiveType => Type == FieldType.Formula && Formula is not null ? Formula.ResultType : Type;
}

/// <summary>选项（契约 §3.4）。</summary>
public sealed record FieldOption
{
    /// <summary>选项值。</summary>
    public required string Value { get; init; }

    /// <summary>名称资源键（预置枚举 <c>enum.*</c>）。</summary>
    public string? LabelKey { get; init; }

    /// <summary>名称文本（租户自定义选项）。</summary>
    public string? Label { get; init; }

    /// <summary>已停用：已有数据照常显示，新录入不可选。省略为 false。</summary>
    public bool? Disabled { get; init; }
}

/// <summary>引用配置（契约 §3.4）。</summary>
public sealed record ReferenceOptions
{
    /// <summary>被引用的业务对象代码，如 <c>basedata.uom</c>。</summary>
    public required string ObjectCode { get; init; }

    /// <summary>候选项查询接口（GET，参数 keyword / page / pageSize）。</summary>
    public required string LookupUrl { get; init; }
}

/// <summary>附件配置（契约 §3.4）；省略的项用内核默认值。</summary>
public sealed record AttachmentOptions
{
    /// <summary>最多文件数。</summary>
    public int? MaxCount { get; init; }

    /// <summary>允许的扩展名，如 <c>.pdf</c>。</summary>
    public IReadOnlyList<string>? Accept { get; init; }

    /// <summary>单个文件上限（MB）。</summary>
    public int? MaxSizeMb { get; init; }
}

/// <summary>计算字段配置（契约 §3.4）。表达式不下发给前端。</summary>
public sealed record FormulaOptions
{
    /// <summary>结果类型：text / integer / decimal / date / datetime / switch。</summary>
    public required FieldType ResultType { get; init; }
}

/// <summary>校验规则（契约 §4.3），两端判定方法必须一致。</summary>
public sealed record FieldRules
{
    /// <summary>最少字数（Unicode 码点），仅 text / textarea。</summary>
    public int? MinLength { get; init; }

    /// <summary>最多字数（Unicode 码点），仅 text / textarea。</summary>
    public int? MaxLength { get; init; }

    /// <summary>最小值（含），十进制字符串，仅 integer / decimal。</summary>
    public string? Min { get; init; }

    /// <summary>最大值（含），十进制字符串，仅 integer / decimal。</summary>
    public string? Max { get; init; }

    /// <summary>ECMAScript 正则，整串匹配，仅 text。</summary>
    public string? Pattern { get; init; }
}
