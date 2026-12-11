using System.Text.Json;

namespace Platform.Kernel.Forms;

/// <summary>
/// 表单设计（F-K02，BE-111）：在字段清单之上的布局——分组、每行列数、字段顺序、隐藏、只读、跨列、默认值。
/// 由 <see cref="FormSchemaBuilder.Build"/> 应用到字段清单上；字段本身（类型、必填、规则）仍只来自字段清单，设计只能改「怎么摆」。
/// </summary>
public sealed record FormLayout
{
    /// <summary>表单代码（契约 §4 <c>formCode</c>）。</summary>
    public required string FormCode { get; init; }

    /// <summary>附加在元数据修订号后面，表单设计变化后前端缓存随之失效。</summary>
    public required string RevisionSuffix { get; init; }

    /// <summary>表单级默认列数，1–4。</summary>
    public required int Columns { get; init; }

    /// <summary>分组，按顺序自上而下。</summary>
    public required IReadOnlyList<FormLayoutGroup> Groups { get; init; }
}

/// <summary>设计中的一个分组。</summary>
public sealed record FormLayoutGroup
{
    /// <summary>分组代码，表单内唯一，小写下划线。</summary>
    public required string Code { get; init; }

    /// <summary>分组标题（租户录入的文本）。</summary>
    public required string Title { get; init; }

    /// <summary>列数 1–4，省略取表单级。</summary>
    public int? Columns { get; init; }

    /// <summary>组内字段，按顺序。</summary>
    public required IReadOnlyList<FormLayoutField> Fields { get; init; }
}

/// <summary>设计中的一个字段位置。</summary>
public sealed record FormLayoutField
{
    /// <summary>字段键。</summary>
    public required string Key { get; init; }

    /// <summary>布局隐藏：不渲染，值照常回显与提交。</summary>
    public bool? Hidden { get; init; }

    /// <summary>只读：仅编辑表单生效（新建时用户需要能填写）。</summary>
    public bool? Readonly { get; init; }

    /// <summary>占几列，1 ≤ span ≤ 分组列数；超出时按分组列数收敛。</summary>
    public int? Span { get; init; }

    /// <summary>新建时的默认值，类型同字段值；仅新建表单下发。</summary>
    public JsonElement? DefaultValue { get; init; }
}

/// <summary>
/// 为当前用户选定表单设计：用户的角色命中某套表单的角色即用它；多个命中取最早创建的；都不命中取标为默认的；
/// 没有任何设计时返回 <see langword="null"/>（用内置的默认表单）。Scoped。
/// </summary>
public interface IFormLayoutProvider
{
    /// <summary>选定的设计；<see langword="null"/> 表示内置默认表单。</summary>
    Task<FormLayout?> ResolveAsync(string objectCode, CancellationToken cancellationToken);
}
