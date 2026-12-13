using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Notifications.Domain;

namespace Platform.Kernel.Notifications.Persistence;

/// <summary>消息中心的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.TitleKey).IsRequired();
            entity.Property(item => item.Category).IsRequired();
            entity.Property(item => item.Args).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.UserId, item.Id }).HasDatabaseName("ix_notification_user");
            entity.HasIndex(item => new { item.TenantId, item.UserId })
                .HasFilter("read_at is null")
                .HasDatabaseName("ix_notification_user_unread");
        });
}
