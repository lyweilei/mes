using System.Text.Json;

namespace Platform.Kernel.Auditing;

/// <summary>操作日志分类（F-K10）。</summary>
public static class AuditCategories
{
    /// <summary>业务数据的新增 / 修改 / 删除。</summary>
    public const string Data = "data";

    /// <summary>登录。</summary>
    public const string Auth = "auth";

    /// <summary>权限变更（角色、功能权限、数据范围、字段权限、成员）。</summary>
    public const string Permission = "permission";

    /// <summary>配置变更（自定义字段、编码规则等）。</summary>
    public const string Config = "config";

    /// <summary>导入导出。</summary>
    public const string ImportExport = "import_export";

    public static IReadOnlyList<string> All { get; } = [Data, Auth, Permission, Config, ImportExport];
}

/// <summary>操作日志动作。</summary>
public static class AuditActions
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
    public const string Login = "login";
    public const string Export = "export";
    public const string Import = "import";
}

/// <summary>一个字段的变更：新增时 <see cref="Old"/> 为空，删除时 <see cref="New"/> 为空。</summary>
public sealed record FieldChange
{
    /// <summary>字段键（预置字段 camelCase，自定义字段 <c>ext.{编码}</c>）。</summary>
    public required string Field { get; init; }

    public JsonElement? Old { get; init; }

    public JsonElement? New { get; init; }
}

/// <summary>一条要写入的操作日志。操作人、租户、时间由写入方填写。</summary>
public sealed record AuditEntry
{
    public required string Category { get; init; }

    public required string Action { get; init; }

    /// <summary>业务对象代码；登录等没有对象的为空。</summary>
    public string? ObjectCode { get; init; }

    public Guid? RecordId { get; init; }

    /// <summary>记录标识的显示文本（如物料编码）。</summary>
    public string? RecordLabel { get; init; }

    public IReadOnlyList<FieldChange> Changes { get; init; } = [];

    /// <summary>补充说明（如导出的行数、筛选条件摘要）。</summary>
    public string? Detail { get; init; }
}

/// <summary>
/// 写操作日志（独立事务）。需要与业务写入同事务时用数据层的 <c>TenantDbContext.WriteAuditAsync</c>；
/// 实体变更由 <c>[Audited]</c> 拦截器自动记录，不必手写。
/// </summary>
public interface IAuditLog
{
    /// <summary>以当前租户与用户写一条日志。</summary>
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken);

    /// <summary>以指定租户与用户写一条日志（登录链路等租户上下文尚未建立的场景）。</summary>
    Task WriteForAsync(Guid tenantId, Guid? userId, AuditEntry entry, CancellationToken cancellationToken);
}
