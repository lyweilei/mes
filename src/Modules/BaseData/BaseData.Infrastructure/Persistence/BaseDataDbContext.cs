using BaseData.Domain.Departments;
using BaseData.Domain.Materials;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace BaseData.Infrastructure.Persistence;

/// <summary>基础资料模块的租户上下文，schema <c>basedata</c>。<c>tenant_id</c>、全局过滤器、RLS、<c>ext</c> 列与 GIN 索引、<c>xmin</c> 并发令牌由内核数据层生成。</summary>
public sealed class BaseDataDbContext(DbContextOptions<BaseDataDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "basedata";

    /// <summary>物料编码唯一索引。</summary>
    internal const string MaterialCodeIndex = "ux_material_tenant_id_code";

    public override string Schema => SchemaName;

    /// <summary>部门编码唯一索引。</summary>
    internal const string DepartmentCodeIndex = "ux_department_tenant_id_code";

    /// <summary>部门上级外键：禁止删除有下级的部门，也禁止挂到不存在的上级下。</summary>
    internal const string DepartmentParentForeignKey = "fk_department_parent_department_id";

    public DbSet<Material> Materials => Set<Material>();

    public DbSet<Department> Departments => Set<Department>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ConfigureMaterial(modelBuilder);
        ConfigureDepartment(modelBuilder);
    }

    private static void ConfigureDepartment(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Department>(entity =>
        {
            entity.HasKey(department => department.Id);
            entity.Property(department => department.Id).ValueGeneratedNever();
            entity.Property(department => department.Code).IsRequired();
            entity.Property(department => department.Name).IsRequired();

            entity.HasIndex(department => new { department.TenantId, department.Code })
                .IsUnique()
                .HasDatabaseName(DepartmentCodeIndex);

            // 同一 schema 内的外键（规范 06：只禁止跨 schema）；RESTRICT：有下级不能删
            entity.HasOne<Department>()
                .WithMany()
                .HasForeignKey(department => department.ParentDepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(DepartmentParentForeignKey);
            entity.HasIndex(department => department.ParentDepartmentId).HasDatabaseName("ix_department_parent_department_id");
        });

    private static void ConfigureMaterial(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Material>(entity =>
        {
            entity.HasKey(material => material.Id);
            entity.Property(material => material.Id).ValueGeneratedNever();
            entity.Property(material => material.Code).IsRequired();
            entity.Property(material => material.Name).IsRequired();
            entity.Property(material => material.UnitName).IsRequired();

            // 物料唯一性只以物料编码判定（F-B03），编码在租户内唯一（docs/standards/06 §6）
            entity.HasIndex(material => new { material.TenantId, material.Code })
                .IsUnique()
                .HasDatabaseName(MaterialCodeIndex);
        });
}
