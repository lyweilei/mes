namespace BaseData.Contracts.Users;

/// <summary>用户（PRD F-B09）。</summary>
public sealed record UserDto
{
    public required Guid Id { get; init; }

    /// <summary>账号：租户内唯一，仅用于在系统内区分用户，不用于登录。</summary>
    public required string Account { get; init; }

    public required string Name { get; init; }

    /// <summary>手机号：登录凭证，全平台唯一。</summary>
    public required string Phone { get; init; }

    /// <summary>所属部门（可多选）。</summary>
    public required IReadOnlyList<Guid> DepartmentIds { get; init; }

    public required bool IsEnabled { get; init; }

    /// <summary>是否租户管理员：每个租户唯一、开通时自动生成，不能停用、不能删除。</summary>
    public required bool IsTenantAdmin { get; init; }

    /// <summary>乐观并发版本，修改时带回。</summary>
    public required long Version { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>新增 / 修改用户。</summary>
public sealed record SaveUserRequest
{
    /// <summary>账号；新增时必填，修改时只能与原值相同。</summary>
    public string? Account { get; init; }

    public string? Name { get; init; }

    /// <summary>手机号；新增时必填，修改时只能与原值相同（换绑走专门操作）。</summary>
    public string? Phone { get; init; }

    /// <summary>所属部门；修改时整体替换，省略视为清空。</summary>
    public IReadOnlyList<Guid>? DepartmentIds { get; init; }

    /// <summary>启用状态，缺省为启用。</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>修改时必填，与库中不一致返回 409；新增时省略。</summary>
    public long? Version { get; init; }
}

/// <summary>向新手机号发送换绑验证码。</summary>
public sealed record SendPhoneChangeCodeRequest
{
    /// <summary>新手机号（11 位大陆号码）。</summary>
    public string? NewPhone { get; init; }
}

/// <summary>换绑手机号：新号码 + 发到新号码上的验证码。</summary>
public sealed record ChangePhoneRequest
{
    public string? NewPhone { get; init; }

    /// <summary>发到新号码上的验证码。</summary>
    public string? Code { get; init; }

    /// <summary>读取用户时得到的版本，与库中不一致返回 409。</summary>
    public long? Version { get; init; }
}

/// <summary>用户列表（分页，按账号排序）。</summary>
public sealed record UserListResponse
{
    public required IReadOnlyList<UserDto> Items { get; init; }

    public required int Total { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }
}

/// <summary>用户列表的查询条件。</summary>
public sealed record UserListQuery
{
    public const int MaxPageSize = 200;

    /// <summary>在账号、姓名、手机号中模糊匹配。</summary>
    public string? Keyword { get; init; }

    /// <summary>所属部门（仅直属，不含下级部门）。</summary>
    public Guid? DepartmentId { get; init; }

    public bool? IsEnabled { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

/// <summary>启用用户数配额（PRD F-O03）：已用 / 购买。停用的用户不占名额。</summary>
public sealed record UserQuotaDto
{
    /// <summary>已启用的用户数。</summary>
    public required int Used { get; init; }

    /// <summary>购买数；为空表示不限制。</summary>
    public int? Limit { get; init; }

    /// <summary>是否还能新增或启用用户（已用 &lt; 购买数，或不限制）。</summary>
    public required bool CanAdd { get; init; }
}

/// <summary>按 ID 批量解析姓名的响应（ADR 0067）：只含 ID 与姓名；不存在或不属于本租户的 ID 不出现。</summary>
public sealed record UserNamesResponse
{
    /// <summary>单次最多解析的 ID 个数。</summary>
    public const int MaxIds = 100;

    public required IReadOnlyList<UserNameDto> Items { get; init; }
}

public sealed record UserNameDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }
}
