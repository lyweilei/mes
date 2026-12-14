using Platform.Kernel.Forms;

namespace Platform.Kernel.Metadata;

/// <summary>表单设计（F-K02）。</summary>
public sealed record FormDefinitionDto
{
    public required Guid Id { get; init; }

    /// <summary>名称，对象内唯一。</summary>
    public required string Name { get; init; }

    /// <summary>默认表单：用户的角色没有命中任何一套时使用。</summary>
    public required bool IsDefault { get; init; }

    /// <summary>使用本套表单的角色。</summary>
    public required IReadOnlyList<Guid> RoleIds { get; init; }

    /// <summary>表单级默认列数 1–4。</summary>
    public required int Columns { get; init; }

    public required IReadOnlyList<FormLayoutGroup> Groups { get; init; }

    /// <summary>明细子表的设计：列顺序、隐藏、只读、列宽、新行默认值（ADR 0057 #6）。</summary>
    public required IReadOnlyList<FormLayoutDetail> Details { get; init; }

    /// <summary>读取时的版本，修改时原样带回，不一致返回 409。</summary>
    public required uint Version { get; init; }
}

/// <summary>
/// 新增 / 修改表单设计。字段只能引用对象的字段清单（含全部预置与自定义字段，不受当前用户字段权限影响）；
/// 没有放置的字段在渲染时追加到最后一个分组。
/// </summary>
public sealed record SaveFormDefinitionRequest
{
    /// <summary>修改时必填：读取时得到的版本。</summary>
    public uint? Version { get; init; }

    /// <summary>名称，至多 50 字，对象内不重名。</summary>
    public string? Name { get; init; }

    /// <summary>设为默认表单；同对象原来的默认表单随之取消。</summary>
    public bool? IsDefault { get; init; }

    /// <summary>使用本套表单的角色，须存在；一个角色在一个对象下至多属于一套表单。省略即没有。</summary>
    public IReadOnlyList<Guid>? RoleIds { get; init; }

    /// <summary>表单级默认列数 1–4。</summary>
    public int? Columns { get; init; }

    /// <summary>分组，至少一个、至多 20 个；每组至少一个字段，同一字段只能放在一处。</summary>
    public IReadOnlyList<FormLayoutGroup>? Groups { get; init; }

    /// <summary>明细子表的设计；新增时省略即没有，修改时省略即保持原设计（传空数组才清除）；子表键不重复，列键在子表内不重复，列宽 ≥ 1。子表与列是否存在随业务对象声明，不在保存时拒绝（保存的设计里已不存在的列渲染时忽略）。</summary>
    public IReadOnlyList<FormLayoutDetail>? Details { get; init; }
}
