using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.Jobs.Domain;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Jobs.Persistence;

/// <summary>任务中心的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class JobDbContext(DbContextOptions<JobDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<JobTask> Tasks => Set<JobTask>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobTask>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Type).IsRequired();
            entity.Property(item => item.TitleKey).IsRequired();
            entity.Property(item => item.TitleArgs).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.Payload).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.Property(item => item.Result).HasColumnType("jsonb");
            entity.Property(item => item.ErrorArgs).HasColumnType("jsonb");
            entity.HasIndex(item => new { item.TenantId, item.UserId, item.Id }).HasDatabaseName("ix_job_task_user");
        });
    }
}
