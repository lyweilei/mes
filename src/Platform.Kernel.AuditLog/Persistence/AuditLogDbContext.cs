using Microsoft.EntityFrameworkCore;
using Platform.Kernel.AuditLog.Domain;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.AuditLog.Persistence;

/// <summary>操作日志的租户上下文，schema <c>kernel</c>。公开是为了让测试夹具能为它建表。</summary>
public sealed class AuditLogDbContext(DbContextOptions<AuditLogDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    internal DbSet<AuditLogEntry> Entries => Set<AuditLogEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.ToTable("audit_log");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Category).IsRequired();
            entity.Property(item => item.Action).IsRequired();
            entity.Property(item => item.Changes).HasColumnType("jsonb").IsRequired();

            // 单据「变更记录」：按对象 + 记录取，时间倒序；全局日志：按时间 / 分类 / 操作人
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode, item.RecordId, item.OccurredAt }).HasDatabaseName("ix_audit_log_record");
            entity.HasIndex(item => new { item.TenantId, item.OccurredAt }).HasDatabaseName("ix_audit_log_occurred_at");
            entity.HasIndex(item => new { item.TenantId, item.Category, item.OccurredAt }).HasDatabaseName("ix_audit_log_category");
            entity.HasIndex(item => new { item.TenantId, item.UserId, item.OccurredAt }).HasDatabaseName("ix_audit_log_user_id");
        });
}
