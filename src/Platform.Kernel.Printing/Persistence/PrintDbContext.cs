using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Printing.Domain;

namespace Platform.Kernel.Printing.Persistence;

/// <summary>打印模板的租户上下文，schema <c>kernel</c>。</summary>
internal sealed class PrintDbContext(DbContextOptions<PrintDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public override string Schema => SchemaName;

    public DbSet<PrintTemplate> Templates => Set<PrintTemplate>();

    /// <summary>版面整体以 JSON（camelCase、省略 null）存入 jsonb，不是导航到其他实体：用约定声明，EF 才不会把版面里的类型当成实体。</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<PrintLayout>()
            .HaveColumnType("jsonb")
            .HaveConversion<LayoutConverter, LayoutComparer>();
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PrintTemplate>(entity =>
        {
            entity.ToTable("print_template");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.ObjectCode).IsRequired();
            entity.Property(item => item.Name).IsRequired();
            entity.Property(item => item.Layout).IsRequired();

            // 名称在对象内唯一；一个对象至多一套默认模板
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode, item.Name })
                .IsUnique()
                .HasDatabaseName("ux_print_template_name");
            entity.HasIndex(item => new { item.TenantId, item.ObjectCode })
                .IsUnique()
                .HasFilter("is_default")
                .HasDatabaseName("ux_print_template_default");
        });

    internal sealed class LayoutConverter() : ValueConverter<PrintLayout, string>(
        layout => JsonSerializer.Serialize(layout, _json),
        json => JsonSerializer.Deserialize<PrintLayout>(json, _json)!); // 列中只会写入非 null 的值

    internal sealed class LayoutComparer() : ValueComparer<PrintLayout>(
        (left, right) => JsonSerializer.Serialize(left, _json) == JsonSerializer.Serialize(right, _json),
        layout => JsonSerializer.Serialize(layout, _json).GetHashCode(StringComparison.Ordinal),
        layout => JsonSerializer.Deserialize<PrintLayout>(JsonSerializer.Serialize(layout, _json), _json)!);
}
