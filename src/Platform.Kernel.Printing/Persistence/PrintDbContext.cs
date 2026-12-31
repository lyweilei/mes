using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Printing.Domain;

namespace Platform.Kernel.Printing.Persistence;

/// <summary>打印模板的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class PrintDbContext(DbContextOptions<PrintDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public override string Schema => SchemaName;

    public DbSet<PrintTemplate> Templates => Set<PrintTemplate>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PrintTemplate>(entity =>
        {
            entity.ToTable("print_template");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ObjectCode).IsRequired();
            entity.Property(item => item.Name).IsRequired();
            // 版面整体是 JSON（camelCase、省略 null），v1 / v2 都可能出现，所以存原始文本，读取时按 version 解析（PrintLayoutDocument）
            entity.Property(item => item.LayoutJson).HasColumnName("layout").HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.IsSystem).HasDefaultValue(false);

            // 名称在对象内唯一；一个对象至多一套默认模板
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode, item.Name })
                .IsUnique()
                .HasDatabaseName("ux_print_template_name");
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode })
                .IsUnique()
                .HasFilter("is_default")
                .HasDatabaseName("ux_print_template_default");
        });
}
