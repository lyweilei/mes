namespace BaseData.Contracts.MaterialCategories;

/// <summary>物料分类（PRD F-B02）。</summary>
public sealed record MaterialCategoryDto
{
    public required Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }

    /// <summary>上级分类；为空即顶级分类。</summary>
    public Guid? ParentId { get; init; }

    /// <summary>物料编码分类段的取值；为空时物料编码的分类段用分类编码。</summary>
    public string? CodeSegment { get; init; }

    /// <summary>乐观并发版本，修改时带回。</summary>
    public required long Version { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>新增 / 修改物料分类。</summary>
public sealed record SaveMaterialCategoryRequest
{
    /// <summary>
    /// 分类编码。新增时：编码方式为手工必填；自动编码忽略；自动可改填了就用填的；修改时只能与原值相同。
    /// 编码方式见编码规则（<c>basedata.material_category</c>）。
    /// </summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    public Guid? ParentId { get; init; }

    /// <summary>物料编码分类段的取值，可空；字母、数字、<c>-_./</c>，最长 30。</summary>
    public string? CodeSegment { get; init; }

    /// <summary>修改时必填，与库中不一致返回 409；新增时省略。</summary>
    public long? Version { get; init; }
}

/// <summary>物料分类列表：租户的全部分类（平铺，按编码排序），前端按 <c>parentId</c> 组树。</summary>
public sealed record MaterialCategoryListResponse
{
    public required IReadOnlyList<MaterialCategoryDto> Items { get; init; }
}
