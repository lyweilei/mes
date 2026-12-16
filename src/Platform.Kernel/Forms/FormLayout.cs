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

    /// <summary>明细子表的设计（契约 §4.4、ADR 0057 #6）；没有设计的子表按代码声明的列顺序、不隐藏。</summary>
    public IReadOnlyList<FormLayoutDetail>? Details { get; init; }
}

/// <summary>设计中的一个明细子表：列顺序、隐藏、只读、列宽、新行默认值。</summary>
public sealed record FormLayoutDetail
{
    /// <summary>子表键（<see cref="Schemas.FormDetail.Key"/>）。</summary>
    public required string Key { get; init; }

    /// <summary>列，按显示顺序；没有放置的列（之后新增的自定义列）追加到最后。</summary>
    public required IReadOnlyList<FormLayoutDetailColumn> Columns { get; init; }
}

/// <summary>设计中的一个子表列。</summary>
public sealed record FormLayoutDetailColumn
{
    /// <summary>列键（明细对象的字段键）。</summary>
    public required string Key { get; init; }

    /// <summary>列隐藏：不渲染，值照常回显与提交。</summary>
    public bool? Hidden { get; init; }

    /// <summary>只读：整个子表为只读之外，本列单独只读（新增行时同样生效以外的行为同表头：仅编辑表单）。</summary>
    public bool? Readonly { get; init; }

    /// <summary>列宽（像素），≥ 1。</summary>
    public int? Width { get; init; }

    /// <summary>新增行时填入的默认值，类型同字段值（新建、编辑表单都适用，ADR 0057 #13）。</summary>
    public JsonElement? DefaultValue { get; init; }
}

/// <summary>
/// 业务对象声明的一张明细子表（ADR 0057）：键、行对象的字段清单（已应用该对象的字段权限）与行数限制。
/// 由模块在产出表单 Schema 时给出，<see cref="FormSchemaBuilder.Build"/> 把它变成 <see cref="Schemas.FormDetail"/>。
/// </summary>
public sealed record DetailDeclaration
{
    /// <summary>子表键，camelCase，不能与表头字段重名。</summary>
    public required string Key { get; init; }

    /// <summary>行对应的业务对象代码。</summary>
    public required string ObjectCode { get; init; }

    /// <summary>标题资源键。</summary>
    public required string TitleKey { get; init; }

    /// <summary>行对象的字段清单。</summary>
    public required Metadata.ObjectFieldSet Fields { get; init; }

    /// <summary>最少行数。</summary>
    public int? MinRows { get; init; }

    /// <summary>最多行数；省略即不限。</summary>
    public int? MaxRows { get; init; }

    /// <summary>整个子表只读（如单据已生效）。</summary>
    public bool Readonly { get; init; }

    /// <summary>选择器子表的选择列（契约 §4.4，1.2）；省略即普通表格。</summary>
    public string? PickerColumn { get; init; }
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
