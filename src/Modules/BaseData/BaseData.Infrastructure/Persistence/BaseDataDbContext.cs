using BaseData.Domain.Materials;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Infrastructure.Persistence;

/// <summary>基础资料模块的租户上下文，schema <c>basedata</c>。<c>tenant_id</c>、全局过滤器、RLS、<c>ext</c> 列与 GIN 索引由内核数据层生成。</summary>
public sealed class BaseDataDbContext(DbContextOptions<BaseDataDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "basedata";

    /// <summary>物料编码唯一索引。</summary>
    internal const string MaterialCodeIndex = "ux_material_tenant_id_code";

    public override string Schema => SchemaName;

    public DbSet<Material> Materials => Set<Material>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Material>(entity =>
        {
            entity.HasKey(material => material.Id);
            entity.Property(material => material.Id).ValueGeneratedNever();
            entity.Property(material => material.Code).IsRequired();
            entity.Property(material => material.Name).IsRequired();
            entity.Property(material => material.UnitName).IsRequired();
            entity.Property(material => material.Version).IsRowVersion();

            // 物料唯一性只以物料编码判定（F-B03），编码在租户内唯一（docs/standards/06 §6）
            entity.HasIndex(material => new { material.TenantId, material.Code })
                .IsUnique()
                .HasDatabaseName(MaterialCodeIndex);
        });
}
