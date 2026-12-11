using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>已保存的列表视图（契约 §5.3 <c>ListView</c> 加上并发版本与编辑权限）。</summary>
public sealed record ListViewDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required ListViewScope Scope { get; init; }

    public required IReadOnlyList<ListColumn> Columns { get; init; }

    public IReadOnlyList<FilterCondition>? Filters { get; init; }

    public IReadOnlyList<SortSpec>? Sort { get; init; }

    /// <summary>读取时的版本，修改时原样带回，不一致返回 409。</summary>
    public required uint Version { get; init; }

    /// <summary>当前用户能否修改 / 删除：个人视图为本人，公共视图需要发布权限。</summary>
    public required bool Editable { get; init; }
}

/// <summary>新增 / 修改视图。修改时 <see cref="Scope"/> 省略或与原值一致，范围创建后不能变（个人 ↔ 公共请另存）。</summary>
public sealed record SaveListViewRequest
{
    /// <summary>修改时必填：读取时得到的版本。</summary>
    public uint? Version { get; init; }

    /// <summary>视图名称，至多 50 字；个人视图在本人名下不重名，公共视图在对象内不重名。</summary>
    public string? Name { get; init; }

    /// <summary>新增必填；<c>public</c> 需要权限 <c>kernel.listview.publish</c>。</summary>
    public ListViewScope? Scope { get; init; }

    /// <summary>显示的列，按顺序，至少一列，字段须在当前用户的列表 Schema 中。</summary>
    public IReadOnlyList<ListColumn>? Columns { get; init; }

    /// <summary>筛选条件（且）：字段须可筛选、运算符须在字段允许的范围内。</summary>
    public IReadOnlyList<FilterCondition>? Filters { get; init; }

    /// <summary>排序：字段须可排序。</summary>
    public IReadOnlyList<SortSpec>? Sort { get; init; }
}
