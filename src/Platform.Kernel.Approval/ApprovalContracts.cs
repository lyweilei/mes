namespace Platform.Kernel.Approval;

/// <summary>审批节点（接口形态）。<see cref="Kind"/>：<c>user</c> / <c>role</c> / <c>superior</c> / <c>department_leader</c>；<see cref="SignMode"/>：<c>all</c>（会签）/ <c>any</c>（或签）。</summary>
public sealed record ApprovalNodeDto
{
    public string? Kind { get; init; }

    public string? SignMode { get; init; }

    public IReadOnlyList<Guid>? UserIds { get; init; }

    public Guid? RoleId { get; init; }

    public int? Level { get; init; }

    public Guid? DepartmentId { get; init; }
}

/// <summary>可配置审批流的对象及其流程。</summary>
public sealed record ApprovalFlowDto
{
    public required string ObjectCode { get; init; }

    /// <summary>对象显示名资源键。</summary>
    public required string NameKey { get; init; }

    public required bool IsEnabled { get; init; }

    public required IReadOnlyList<ApprovalNodeDto> Nodes { get; init; }

    /// <summary>租户是否保存过流程。</summary>
    public required bool IsConfigured { get; init; }

    /// <summary>已保存过的流程的版本，修改时带回。</summary>
    public long? Version { get; init; }
}

public sealed record SaveApprovalFlowRequest
{
    public bool IsEnabled { get; init; }

    public IReadOnlyList<ApprovalNodeDto>? Nodes { get; init; }

    /// <summary>已保存过的流程必填（乐观并发）。</summary>
    public long? Version { get; init; }
}

/// <summary>办理动作的附言。</summary>
public sealed record ApprovalActionRequest
{
    public string? Comment { get; init; }
}

public sealed record TransferApprovalRequest
{
    public Guid? ToUserId { get; init; }

    public string? Comment { get; init; }
}

/// <summary>待办 / 已办列表项。</summary>
public sealed record ApprovalTaskDto
{
    public required Guid Id { get; init; }

    public required Guid InstanceId { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    public required Guid InitiatorId { get; init; }

    public required int NodeIndex { get; init; }

    /// <summary>待办状态：<c>pending</c> / <c>approved</c> / <c>rejected</c> / <c>transferred</c> / <c>canceled</c>。</summary>
    public required string Status { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ActedAt { get; init; }
}

/// <summary>我发起的审批列表项。</summary>
public sealed record ApprovalInstanceSummaryDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    /// <summary><c>pending</c> / <c>approved</c> / <c>rejected</c> / <c>withdrawn</c> / <c>suspended</c> / <c>returned</c>。</summary>
    public required string Status { get; init; }

    public required Guid InitiatorId { get; init; }

    public required int CurrentNode { get; init; }

    /// <summary>当前是否已有人处理过任务（通过 / 驳回 / 转交）；与「当前节点为首节点」一起决定发起人能否撤回。</summary>
    public required bool HasProcessedTask { get; init; }

    /// <summary>异常挂起的原因；未挂起为空。</summary>
    public ApprovalSuspendReasonDto? SuspendReason { get; init; }

    public required DateTimeOffset SubmittedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}

public sealed record ApprovalTaskProgressDto
{
    public required Guid Id { get; init; }

    public required Guid AssigneeId { get; init; }

    public required string Status { get; init; }

    public string? Comment { get; init; }

    public DateTimeOffset? ActedAt { get; init; }
}

public sealed record ApprovalNodeProgressDto
{
    public required int Index { get; init; }

    public required string Kind { get; init; }

    public required string SignMode { get; init; }

    public required IReadOnlyList<ApprovalTaskProgressDto> Tasks { get; init; }
}

/// <summary>挂起原因：资源键 <c>ui.kernel.approval.reason.{Key}</c> 与占位符参数。</summary>
public sealed record ApprovalSuspendReasonDto(string Key, IReadOnlyDictionary<string, string> Args);

/// <summary>审批进度。</summary>
public sealed record ApprovalInstanceDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required Guid RecordId { get; init; }

    public string? RecordLabel { get; init; }

    public required Guid InitiatorId { get; init; }

    public Guid? DepartmentId { get; init; }

    public required string Status { get; init; }

    public required int CurrentNode { get; init; }

    public ApprovalSuspendReasonDto? SuspendReason { get; init; }

    public required DateTimeOffset SubmittedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    public required IReadOnlyList<ApprovalNodeProgressDto> Nodes { get; init; }
}

/// <summary>游标分页的一页。<see cref="NextCursor"/> 为空表示没有更多；取下一页时原样带回 <c>cursor</c> 参数。</summary>
public sealed record ApprovalPage<T>
{
    public required IReadOnlyList<T> Items { get; init; }

    public string? NextCursor { get; init; }
}

/// <summary>游标：「时间 + ID」组合，对调用方不透明。</summary>
internal static class ApprovalCursor
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 200;

    public static int PageSize(int? limit) => Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);

    public static string Encode(DateTimeOffset at, Guid id) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{at.UtcTicks}|{id:N}")))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>空游标视为第一页（<paramref name="position"/> 为空）；格式不对返回 <see langword="false"/>。</summary>
    public static bool TryParse(string? cursor, out (DateTimeOffset At, Guid Id)? position)
    {
        position = null;
        if (string.IsNullOrEmpty(cursor))
        {
            return true;
        }

        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
            var parts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded)).Split('|');
            if (parts.Length == 2
                && long.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ticks)
                && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks
                && Guid.TryParseExact(parts[1], "N", out var id))
            {
                position = (new DateTimeOffset(ticks, TimeSpan.Zero), id);
                return true;
            }
        }
        catch (FormatException)
        {
        }

        return false;
    }

    /// <summary>多取了一条（<paramref name="take"/> + 1）时说明还有下一页：截掉多余的一条，以最后一条的位置生成游标。</summary>
    public static ApprovalPage<TDto> ToPage<TRow, TDto>(
        List<TRow> rows, int take, Func<TRow, (DateTimeOffset At, Guid Id)> position, Func<IEnumerable<TRow>, IEnumerable<TDto>> map)
    {
        var hasMore = rows.Count > take;
        var page = hasMore ? rows.GetRange(0, take) : rows;
        var last = page.Count > 0 ? position(page[^1]) : default;
        return new ApprovalPage<TDto>
        {
            Items = [.. map(page)],
            NextCursor = hasMore ? Encode(last.At, last.Id) : null,
        };
    }
}
