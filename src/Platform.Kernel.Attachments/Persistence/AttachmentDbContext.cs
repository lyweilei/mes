using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Attachments.Domain;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Attachments.Persistence;

/// <summary>附件的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class AttachmentDbContext(DbContextOptions<AttachmentDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<Attachment> Attachments => Set<Attachment>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Attachment>(entity =>
        {
            entity.ToTable("attachment", table =>
            {
                table.HasCheckConstraint("ck_attachment_status", "status IN ('pending', 'ready')");
                table.HasCheckConstraint("ck_attachment_size", "size >= 0");
            });
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ObjectCode).IsRequired();
            entity.Property(item => item.FileName).IsRequired();
            entity.Property(item => item.Extension).IsRequired();
            entity.Property(item => item.ContentType).IsRequired();
            entity.Property(item => item.StorageKey).IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.HasIndex(item => item.StorageKey).IsUnique().HasDatabaseName("ux_attachment_storage_key");
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode, item.CreatedAt }).HasDatabaseName("ix_attachment_tenant_id_object_code_created_at");
            entity.Ignore(item => item.IsReady);
        });
}
