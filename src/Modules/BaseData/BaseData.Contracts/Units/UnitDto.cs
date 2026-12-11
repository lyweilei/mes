namespace BaseData.Contracts.Units;

/// <summary>计量单位（PRD F-B01）。</summary>
public sealed record UnitDto
{
    public required Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }

    /// <summary>精度位数 0–6。</summary>
    public required int Scale { get; init; }

    /// <summary>取舍规则：<c>half_up</c>（四舍五入）/ <c>up</c>（向上保留）/ <c>down</c>（向下保留）。</summary>
    public required string Rounding { get; init; }

    public required bool IsEnabled { get; init; }

    /// <summary>乐观并发版本，修改时带回。</summary>
    public required long Version { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>新增 / 修改计量单位。</summary>
public sealed record SaveUnitRequest
{
    /// <summary>单位编码；新增时必填，修改时只能与原值相同。</summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    /// <summary>精度位数 0–6。</summary>
    public int? Scale { get; init; }

    /// <summary><c>half_up</c> / <c>up</c> / <c>down</c>。</summary>
    public string? Rounding { get; init; }

    /// <summary>启用状态，缺省为启用。</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>修改时必填，与库中不一致返回 409；新增时省略。</summary>
    public long? Version { get; init; }
}

/// <summary>计量单位列表：租户的全部单位（按编码排序）。</summary>
public sealed record UnitListResponse
{
    public required IReadOnlyList<UnitDto> Items { get; init; }
}
