using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Approval.Domain;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Approval.Persistence;

/// <summary>审批流的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class ApprovalDbContext(DbContextOptions<ApprovalDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<ApprovalFlow> Flows => Set<ApprovalFlow>();

    public DbSet<ApprovalInstance> Instances => Set<ApprovalInstance>();

    public DbSet<ApprovalTask> Tasks => Set<ApprovalTask>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApprovalFlow>(entity =>
        {
            entity.HasKey(flow => flow.Id);
            entity.Property(flow => flow.Id).ValueGeneratedNever();
            entity.Property(flow => flow.ObjectCode).IsRequired();
            entity.Property(flow => flow.Nodes).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(flow => new { flow.TenantId, flow.ObjectCode }).IsUnique().HasDatabaseName("ux_approval_flow_tenant_id_object_code");
        });

        modelBuilder.Entity<ApprovalInstance>(entity =>
        {
            entity.HasKey(instance => instance.Id);
            entity.Property(instance => instance.Id).ValueGeneratedNever();
            entity.Property(instance => instance.ObjectCode).IsRequired();
            entity.Property(instance => instance.Status).IsRequired();
            entity.Property(instance => instance.Nodes).HasColumnType("jsonb").IsRequired();
            entity.Property(instance => instance.SuspendArgs).HasColumnType("jsonb");
            entity.Ignore(instance => instance.IsActive);

            // 一个单据同一时间只有一个进行中（审批中 / 异常挂起）的流程
            entity.HasIndex(instance => new { instance.TenantId, instance.ObjectCode, instance.RecordId })
                .IsUnique()
                .HasFilter("status in ('pending', 'suspended')")
                .HasDatabaseName("ux_approval_instance_tenant_id_object_code_record_id_active");
            entity.HasIndex(instance => new { instance.TenantId, instance.InitiatorId, instance.SubmittedAt }).HasDatabaseName("ix_approval_instance_initiator");
            entity.HasIndex(instance => new { instance.TenantId, instance.Status }).HasDatabaseName("ix_approval_instance_status");
        });

        modelBuilder.Entity<ApprovalTask>(entity =>
        {
            entity.HasKey(task => task.Id);
            entity.Property(task => task.Id).ValueGeneratedNever();
            entity.Property(task => task.Status).IsRequired();
            entity.HasIndex(task => new { task.TenantId, task.AssigneeId, task.Status }).HasDatabaseName("ix_approval_task_assignee");
            entity.HasIndex(task => task.InstanceId).HasDatabaseName("ix_approval_task_instance_id");

            // 一个待办只能被转交一次：同一原始待办最多产生一条转交而来的待办（并发转交的数据库兜底）
            entity.HasIndex(task => new { task.TenantId, task.TransferredFromTaskId })
                .IsUnique()
                .HasFilter("transferred_from_task_id is not null")
                .HasDatabaseName("ux_approval_task_transferred_from");
        });
    }
}
