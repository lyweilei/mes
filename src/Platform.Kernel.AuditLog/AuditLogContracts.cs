using System.Text.Json;
using Platform.Kernel.Auditing;

namespace Platform.Kernel.AuditLog;

/// <summary>一条操作日志（读取）。</summary>
public sealed record AuditLogDto
{
    public required Guid Id { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>操作人（用户 ID）；系统动作为空。显示名由前端按用户列表解析，历史日志的操作人不随用户信息变化。</summary>
    public Guid? UserId { get; init; }

    public required string Category { get; init; }

    public required string Action { get; init; }

    public string? ObjectCode { get; init; }

    public Guid? RecordId { get; init; }

    public string? RecordLabel { get; init; }

    public required IReadOnlyList<FieldChange> Changes { get; init; }

    public string? Detail { get; init; }
}

/// <summary>日志分页结果。</summary>
public sealed record AuditLogPage
{
    public required IReadOnlyList<AuditLogDto> Items { get; init; }

    public required long Total { get; init; }

    public required int Page { get; init; }

    public required int PageSize { get; init; }
}

/// <summary>全局日志查询条件（均可选，AND 组合）。</summary>
public sealed record AuditLogFilter
{
    /// <summary>分类，见 <see cref="AuditCategories"/>。</summary>
    public string? Category { get; init; }

    /// <summary>动作，见 <see cref="AuditActions"/>（如查「删除」）。</summary>
    public string? Action { get; init; }

    public string? ObjectCode { get; init; }

    public Guid? UserId { get; init; }

    /// <summary>起（含）。</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>止（不含）。</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>匹配记录标识或说明。</summary>
    public string? Keyword { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

internal static class AuditJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
