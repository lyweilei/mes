using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Idempotency.Persistence;

/// <summary>幂等记录的租户上下文，schema <c>kernel</c>。租户过滤、RLS、<c>xmin</c> 并发令牌由内核数据层生成。</summary>
internal sealed class IdempotencyDbContext(DbContextOptions<IdempotencyDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public const string TableName = "idempotent_request";

    /// <summary>幂等键唯一索引：租户 + 用户 + 请求标识。</summary>
    public const string KeyIndex = "ux_idempotent_request_tenant_id_user_id_request_id";

    public override string Schema => SchemaName;

    public DbSet<IdempotentRequest> Requests => Set<IdempotentRequest>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<IdempotentRequest>(entity =>
        {
            entity.ToTable(TableName, table => table.HasCheckConstraint(
                "ck_idempotent_request_status",
                $"status IN ('{IdempotentRequest.StatusPending}', '{IdempotentRequest.StatusCompleted}')"));

            entity.HasKey(request => request.Id);
            entity.Property(request => request.Id).ValueGeneratedNever();
            entity.Property(request => request.RequestId).IsRequired();
            entity.Property(request => request.Fingerprint).IsRequired();
            entity.Property(request => request.Status).IsRequired();
            entity.Ignore(request => request.IsCompleted);

            entity.HasIndex(request => new { request.TenantId, request.UserId, request.RequestId })
                .IsUnique()
                .HasDatabaseName(KeyIndex);

            // 清理过期记录（按租户，在 RLS 之内）
            entity.HasIndex(request => new { request.TenantId, request.ExpiresAt })
                .HasDatabaseName("ix_idempotent_request_tenant_id_expires_at");
        });
}
