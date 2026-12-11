using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Auditing;

namespace Platform.Kernel.Data;

/// <summary>
/// 操作日志的写入（F-K10，ADR 0033）：以租户上下文所在事务的连接向 <c>kernel.audit_log</c> 插入，与业务写入同提交、同回滚；
/// 租户 RLS 变量由事务拦截器设置，策略的 <c>WITH CHECK</c> 保证只能写入当前租户。表由日志模块建模（<c>Platform.Kernel.AuditLog</c>），
/// 这里只依赖表与列的约定，一致性由集成测试保证。
/// </summary>
public static class AuditWriter
{
    /// <summary>日志表的 schema 与表名。</summary>
    public const string Table = "kernel.audit_log";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// 在 <paramref name="context"/> 当前事务里写一条日志（与业务写入同事务）。
    /// 操作人取上下文的当前用户；租户取上下文租户，没有租户上下文时抛出异常。
    /// </summary>
    public static Task WriteAuditAsync(this TenantDbContext context, AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entry);

        var tenantId = context.TenantContext.TenantId
            ?? throw new InvalidOperationException("没有租户上下文，不能写操作日志。");
        return InsertAsync(context, tenantId, context.TenantContext.UserId, entry, TimeProvider.System.GetUtcNow(), cancellationToken);
    }

    internal static void Insert(DbContext context, Guid tenantId, Guid? userId, AuditEntry entry, DateTimeOffset now)
    {
        var id = Guid.CreateVersion7();
        var changes = JsonSerializer.Serialize(entry.Changes, _json);
        context.Database.ExecuteSql(
            $"""
             INSERT INTO kernel.audit_log (id, tenant_id, occurred_at, user_id, category, action, object_code, record_id, record_label, changes, detail)
             VALUES ({id}, {tenantId}, {now}, CAST({userId} AS uuid), {entry.Category}, {entry.Action}, CAST({entry.ObjectCode} AS text),
                     CAST({entry.RecordId} AS uuid), CAST({entry.RecordLabel} AS text), CAST({changes} AS jsonb), CAST({entry.Detail} AS text))
             """);
    }

    internal static async Task InsertAsync(
        DbContext context, Guid tenantId, Guid? userId, AuditEntry entry, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        var changes = JsonSerializer.Serialize(entry.Changes, _json);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO kernel.audit_log (id, tenant_id, occurred_at, user_id, category, action, object_code, record_id, record_label, changes, detail)
             VALUES ({id}, {tenantId}, {now}, CAST({userId} AS uuid), {entry.Category}, {entry.Action}, CAST({entry.ObjectCode} AS text),
                     CAST({entry.RecordId} AS uuid), CAST({entry.RecordLabel} AS text), CAST({changes} AS jsonb), CAST({entry.Detail} AS text))
             """,
            cancellationToken).ConfigureAwait(false);
    }
}
