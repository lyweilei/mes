namespace BaseData.Contracts.Users;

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
