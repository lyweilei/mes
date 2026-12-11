using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering.Domain;

namespace Platform.Kernel.Numbering.Persistence;

/// <summary>编码规则的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class NumberingDbContext(DbContextOptions<NumberingDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<NumberingRule> Rules => Set<NumberingRule>();

    public DbSet<NumberingCounter> Counters => Set<NumberingCounter>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NumberingRule>(entity =>
        {
            entity.HasKey(rule => rule.Id);
            entity.Property(rule => rule.Id).ValueGeneratedNever();
            entity.Property(rule => rule.ObjectCode).IsRequired();
            entity.Property(rule => rule.Mode).IsRequired();
            entity.Property(rule => rule.Segments).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(rule => new { rule.TenantId, rule.ObjectCode }).IsUnique().HasDatabaseName("ux_numbering_rule_tenant_id_object_code");
        });

        modelBuilder.Entity<NumberingCounter>(entity =>
        {
            entity.HasKey(counter => new { counter.TenantId, counter.ObjectCode, counter.ScopeKey });
            entity.Property(counter => counter.ObjectCode).IsRequired();
            entity.Property(counter => counter.ScopeKey).IsRequired();
        });
    }
}
