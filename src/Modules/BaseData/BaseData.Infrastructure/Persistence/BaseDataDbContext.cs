using BaseData.Domain.Boms;
using BaseData.Domain.DefectItems;
using BaseData.Domain.Departments;
using BaseData.Domain.Equipments;
using BaseData.Domain.EquipmentTypes;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;
using BaseData.Domain.Units;
using BaseData.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Quantities;

namespace BaseData.Infrastructure.Persistence;

/// <summary>基础资料模块的租户上下文，schema <c>basedata</c>。<c>tenant_id</c>、全局过滤器、RLS、<c>ext</c> 列与 GIN 索引、<c>xmin</c> 并发令牌由内核数据层生成。</summary>
public sealed class BaseDataDbContext(DbContextOptions<BaseDataDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "basedata";

    /// <summary>物料编码唯一索引。</summary>
    internal const string MaterialCodeIndex = "ux_material_tenant_id_code";
    internal const string MaterialCategoryForeignKey = "fk_material_category_id";
    internal const string MaterialUnitForeignKey = "fk_material_uom_id";
    internal const string MaterialDefaultRoutingForeignKey = "fk_material_default_routing_id";

    public override string Schema => SchemaName;

    /// <summary>部门编码唯一索引。</summary>
    internal const string DepartmentCodeIndex = "ux_department_tenant_id_code";

    /// <summary>部门上级外键：禁止删除有下级的部门，也禁止挂到不存在的上级下。</summary>
    internal const string DepartmentParentForeignKey = "fk_department_parent_department_id";

    /// <summary>物料分类编码唯一索引。</summary>
    internal const string MaterialCategoryCodeIndex = "ux_material_category_tenant_id_code";

    /// <summary>物料分类上级外键：禁止删除有子分类的分类，也禁止挂到不存在的上级下。</summary>
    internal const string MaterialCategoryParentForeignKey = "fk_material_category_parent_id";

    /// <summary>计量单位编码唯一索引。</summary>
    internal const string UnitCodeIndex = "ux_unit_tenant_id_code";

    /// <summary>用户账号唯一索引。</summary>
    internal const string UserAccountIndex = "ux_app_user_tenant_id_account";

    /// <summary>每个租户至多一个租户管理员（部分唯一索引）。</summary>
    internal const string TenantAdminIndex = "ux_app_user_tenant_id_admin";

    /// <summary>用户所属部门外键：有用户的部门不能删除。</summary>

    /// <summary>BOM 编码唯一索引。</summary>
    internal const string BomCodeIndex = "ux_bom_tenant_id_code";

    /// <summary>同一父项下版本号唯一。</summary>
    internal const string BomVersionIndex = "ux_bom_tenant_id_parent_material_id_version_no";

    /// <summary>同一父项同一时间至多一个生效的 BOM（部分唯一索引，F-B06 规则 4）。</summary>
    internal const string BomActiveIndex = "ux_bom_tenant_id_parent_material_id_active";

    internal const string BomParentMaterialForeignKey = "fk_bom_parent_material_id";
    internal const string BomLineChildMaterialForeignKey = "fk_bom_line_child_material_id";
    internal const string BomLineBomForeignKey = "fk_bom_line_bom_id";

    /// <summary>工艺路线编码唯一索引。</summary>
    internal const string RoutingCodeIndex = "ux_routing_tenant_id_code";

    /// <summary>同一版本链下版本号唯一。</summary>
    internal const string RoutingVersionIndex = "ux_routing_tenant_id_lineage_id_version_no";

    /// <summary>同一版本链同一时间至多一个生效的版本（部分唯一索引，F-B05 规则 1）。</summary>
    internal const string RoutingActiveIndex = "ux_routing_tenant_id_lineage_id_active";

    /// <summary>同一物料同一时间至多出现在一条生效的路线里（部分唯一索引，F-B05 规则 2）。</summary>
    internal const string RoutingMaterialActiveIndex = "ux_routing_material_tenant_id_material_id_active";

    internal const string RoutingMaterialMaterialForeignKey = "fk_routing_material_material_id";
    internal const string RoutingStepProcessForeignKey = "fk_routing_step_process_id";

    public DbSet<Material> Materials => Set<Material>();

    /// <summary>不良品项编号唯一索引。</summary>
    internal const string DefectItemCodeIndex = "ux_defect_item_tenant_id_code";

    /// <summary>设备类型编号唯一索引。</summary>
    internal const string EquipmentTypeCodeIndex = "ux_equipment_type_tenant_id_code";

    /// <summary>设备编号唯一索引。</summary>
    internal const string EquipmentCodeIndex = "ux_equipment_tenant_id_code";

    /// <summary>设备对设备类型的外键：被设备选用的设备类型不能被物理删除。</summary>
    internal const string EquipmentTypeForeignKey = "fk_equipment_type_id";

    /// <summary>工序编号唯一索引。</summary>
    internal const string ProcessCodeIndex = "ux_process_tenant_id_code";

    /// <summary>工序报工用户行对用户的外键：被工序选择的用户不能被物理删除。</summary>
    internal const string ProcessReportUserUserForeignKey = "fk_process_report_user_user_id";

    /// <summary>工序不良品项行对不良品项的外键：被工序选择的不良品项不能被物理删除。</summary>
    internal const string ProcessDefectItemItemForeignKey = "fk_process_defect_item_defect_item_id";

    public DbSet<Process> Processes => Set<Process>();

    public DbSet<ProcessReportUser> ProcessReportUsers => Set<ProcessReportUser>();

    public DbSet<ProcessDefectItem> ProcessDefectItems => Set<ProcessDefectItem>();

    public DbSet<DefectItem> DefectItems => Set<DefectItem>();

    public DbSet<EquipmentType> EquipmentTypes => Set<EquipmentType>();

    public DbSet<Equipment> Equipments => Set<Equipment>();

    public DbSet<Routing> Routings => Set<Routing>();

    public DbSet<RoutingMaterial> RoutingMaterials => Set<RoutingMaterial>();

    public DbSet<RoutingStep> RoutingSteps => Set<RoutingStep>();

    public DbSet<Bom> Boms => Set<Bom>();

    public DbSet<BomLine> BomLines => Set<BomLine>();

    public DbSet<AppUser> Users => Set<AppUser>();

    public DbSet<Unit> Units => Set<Unit>();

    public DbSet<Department> Departments => Set<Department>();

    public DbSet<MaterialCategory> MaterialCategories => Set<MaterialCategory>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ConfigureMaterial(modelBuilder);
        ConfigureBom(modelBuilder);
        ConfigureRouting(modelBuilder);
        ConfigureDefectItem(modelBuilder);
        ConfigureEquipment(modelBuilder);
        ConfigureProcess(modelBuilder);
        ConfigureDepartment(modelBuilder);
        ConfigureUnit(modelBuilder);
        ConfigureMaterialCategory(modelBuilder);
        ConfigureUser(modelBuilder);
    }

    private static void ConfigureProcess(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Process>(entity =>
        {
            entity.HasKey(process => process.Id);
            entity.Property(process => process.Id).ValueGeneratedNever();
            entity.Property(process => process.Code).IsRequired();
            entity.Property(process => process.Name).IsRequired();
            entity.Property(process => process.ProcessingType).IsRequired();
            entity.Property(process => process.Status).IsRequired();
            entity.Ignore(process => process.IsEnabled);
            entity.HasIndex(process => new { process.TenantId, process.Code }).IsUnique().HasDatabaseName(ProcessCodeIndex);

            entity.HasMany(process => process.ReportUsers)
                .WithOne()
                .HasForeignKey(row => row.ProcessId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_process_report_user_process_id");
            entity.Navigation(process => process.ReportUsers).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasMany(process => process.DefectItems)
                .WithOne()
                .HasForeignKey(row => row.ProcessId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_process_defect_item_process_id");
            entity.Navigation(process => process.DefectItems).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<ProcessReportUser>(entity =>
        {
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(row => row.UserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(ProcessReportUserUserForeignKey);
            // 不加 (process_id, user_id) 唯一约束：同一次保存里「删旧行再加同目标新行」会因 EF 先插后删而短暂冲突，重复由用例校验
            entity.HasIndex(row => row.ProcessId).HasDatabaseName("ix_process_report_user_process_id");
            entity.HasIndex(row => row.UserId).HasDatabaseName("ix_process_report_user_user_id");
        });

        modelBuilder.Entity<ProcessDefectItem>(entity =>
        {
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasOne<DefectItem>()
                .WithMany()
                .HasForeignKey(row => row.DefectItemId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(ProcessDefectItemItemForeignKey);
            entity.HasIndex(row => row.ProcessId).HasDatabaseName("ix_process_defect_item_process_id");
            entity.HasIndex(row => row.DefectItemId).HasDatabaseName("ix_process_defect_item_defect_item_id");
        });
    }

    private static void ConfigureDefectItem(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<DefectItem>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Code).IsRequired();
            entity.Property(item => item.Name).IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.Ignore(item => item.IsEnabled);
            entity.HasIndex(item => new { item.TenantId, item.Code }).IsUnique().HasDatabaseName(DefectItemCodeIndex);
        });

    private static void ConfigureEquipment(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EquipmentType>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Code).IsRequired();
            entity.Property(item => item.Name).IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.Ignore(item => item.IsEnabled);
            entity.HasIndex(item => new { item.TenantId, item.Code }).IsUnique().HasDatabaseName(EquipmentTypeCodeIndex);
        });

        modelBuilder.Entity<Equipment>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Code).IsRequired();
            entity.Property(item => item.Name).IsRequired();
            entity.Property(item => item.Status).IsRequired();
            entity.Property(item => item.PurchaseDate).HasColumnType("date");
            entity.HasOne<EquipmentType>()
                .WithMany()
                .HasForeignKey(item => item.TypeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(EquipmentTypeForeignKey);
            entity.HasIndex(item => new { item.TenantId, item.Code }).IsUnique().HasDatabaseName(EquipmentCodeIndex);
            entity.HasIndex(item => item.TypeId).HasDatabaseName("ix_equipment_type_id");
        });
    }

    private static void ConfigureBom(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Bom>(entity =>
        {
            entity.HasKey(bom => bom.Id);
            entity.Property(bom => bom.Id).ValueGeneratedNever();
            entity.Property(bom => bom.Code).IsRequired();
            entity.Property(bom => bom.VersionNo).IsRequired();
            entity.Property(bom => bom.Status).IsRequired();

            entity.HasIndex(bom => new { bom.TenantId, bom.Code }).IsUnique().HasDatabaseName(BomCodeIndex);
            entity.HasIndex(bom => new { bom.TenantId, bom.ParentMaterialId, bom.VersionNo }).IsUnique().HasDatabaseName(BomVersionIndex);
            entity.HasIndex(bom => new { bom.TenantId, bom.ParentMaterialId })
                .IsUnique()
                .HasFilter("status = 'active'")
                .HasDatabaseName(BomActiveIndex);

            // 同一 schema 内的外键：被 BOM 引用的物料不能被物理删除
            entity.HasOne<Material>()
                .WithMany()
                .HasForeignKey(bom => bom.ParentMaterialId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(BomParentMaterialForeignKey);

            entity.HasMany(bom => bom.Lines)
                .WithOne()
                .HasForeignKey(line => line.BomId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName(BomLineBomForeignKey);
            entity.Navigation(bom => bom.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<BomLine>(entity =>
        {
            entity.HasKey(line => line.Id);
            entity.Property(line => line.Id).ValueGeneratedNever();
            entity.Property(line => line.Qty).HasPrecision(18, 6);
            entity.Property(line => line.LossRate).HasPrecision(5, 2);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("ck_bom_line_qty", "qty > 0");
                table.HasCheckConstraint("ck_bom_line_loss_rate", "loss_rate between 0 and 100");
            });

            entity.HasOne<Material>()
                .WithMany()
                .HasForeignKey(line => line.ChildMaterialId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(BomLineChildMaterialForeignKey);

            // 行号不加唯一约束：重排行号时 EF 逐行更新，中间状态会短暂重复
            entity.HasIndex(line => new { line.BomId, line.LineNo }).HasDatabaseName("ix_bom_line_bom_id_line_no");
            entity.HasIndex(line => line.ChildMaterialId).HasDatabaseName("ix_bom_line_child_material_id");
        });
    }

    private static void ConfigureRouting(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Routing>(entity =>
        {
            entity.HasKey(routing => routing.Id);
            entity.Property(routing => routing.Id).ValueGeneratedNever();
            entity.Property(routing => routing.Code).IsRequired();
            entity.Property(routing => routing.Name).IsRequired();
            entity.Property(routing => routing.VersionNo).IsRequired();
            entity.Property(routing => routing.Status).IsRequired();

            entity.HasIndex(routing => new { routing.TenantId, routing.Code }).IsUnique().HasDatabaseName(RoutingCodeIndex);
            entity.HasIndex(routing => new { routing.TenantId, routing.LineageId, routing.VersionNo }).IsUnique().HasDatabaseName(RoutingVersionIndex);
            entity.HasIndex(routing => new { routing.TenantId, routing.LineageId })
                .IsUnique()
                .HasFilter("status = 'active'")
                .HasDatabaseName(RoutingActiveIndex);

            entity.HasMany(routing => routing.Materials)
                .WithOne()
                .HasForeignKey(row => row.RoutingId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_routing_material_routing_id");
            entity.Navigation(routing => routing.Materials).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasMany(routing => routing.Steps)
                .WithOne()
                .HasForeignKey(step => step.RoutingId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_routing_step_routing_id");
            entity.Navigation(routing => routing.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<RoutingMaterial>(entity =>
        {
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasOne<Material>()
                .WithMany()
                .HasForeignKey(row => row.MaterialId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(RoutingMaterialMaterialForeignKey);

            // 不加 (routing_id, material_id) 唯一约束：同一次保存里「删旧行再加同物料新行」会因 EF 先插后删而短暂冲突，重复由用例校验
            entity.HasIndex(row => row.RoutingId).HasDatabaseName("ix_routing_material_routing_id");
            entity.HasIndex(row => row.MaterialId).HasDatabaseName("ix_routing_material_material_id");
            entity.HasIndex(row => new { row.TenantId, row.MaterialId })
                .IsUnique()
                .HasFilter("is_active")
                .HasDatabaseName(RoutingMaterialActiveIndex);
        });

        modelBuilder.Entity<RoutingStep>(entity =>
        {
            entity.HasKey(step => step.Id);
            entity.Property(step => step.Id).ValueGeneratedNever();
            entity.Property(step => step.SetupHours).HasPrecision(18, 6);
            entity.Property(step => step.UnitHours).HasPrecision(18, 6);
            entity.Property(step => step.StandardBatch).HasPrecision(18, 6);
            entity.Property(step => step.StandardHours).HasPrecision(18, 6);
            entity.Property(step => step.ProcessingType).IsRequired();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("ck_routing_step_setup_hours", "setup_hours >= 0");
                table.HasCheckConstraint("ck_routing_step_unit_hours", "unit_hours >= 0");
                table.HasCheckConstraint("ck_routing_step_standard_batch", "standard_batch > 0");
                table.HasCheckConstraint("ck_routing_step_standard_hours", "standard_hours >= 0");
            });

            entity.HasOne<Process>()
                .WithMany()
                .HasForeignKey(step => step.ProcessId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(RoutingStepProcessForeignKey);

            // 顺序号不加唯一约束：重排时 EF 逐行更新，中间状态会短暂重复
            entity.HasIndex(step => new { step.RoutingId, step.SeqNo }).HasDatabaseName("ix_routing_step_routing_id_seq_no");
            entity.HasIndex(step => step.ProcessId).HasDatabaseName("ix_routing_step_process_id");
        });
    }

    private static void ConfigureUser(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id).ValueGeneratedNever();
            entity.Property(user => user.Account).IsRequired();
            entity.Property(user => user.Name).IsRequired();
            entity.Property(user => user.Phone).IsRequired();
            entity.Property(user => user.Status).IsRequired();
            entity.Ignore(user => user.IsEnabled);

            // 所属部门：uuid[] 列（契约 1.3 multiReference），GIN 索引供数据范围与按部门筛选（&& / = ANY）
            entity.Property(user => user.DepartmentIds).HasColumnType("uuid[]").HasDefaultValueSql("ARRAY[]::uuid[]");
            entity.HasIndex(user => user.DepartmentIds).HasMethod("gin").HasDatabaseName("gx_app_user_department_ids");

            entity.HasIndex(user => new { user.TenantId, user.Account })
                .IsUnique()
                .HasDatabaseName(UserAccountIndex);

            entity.Property(user => user.IsTenantAdmin).HasDefaultValue(false);
            entity.HasIndex(user => user.TenantId)
                .IsUnique()
                .HasFilter("is_tenant_admin")
                .HasDatabaseName(TenantAdminIndex);

            // 手机号的全平台唯一由平台层账号表保证（ITenantUserAccountRegistry），这里只加租户内普通索引供列表搜索
            entity.HasIndex(user => new { user.TenantId, user.Phone }).HasDatabaseName("ix_app_user_tenant_id_phone");
        });
    }

    private static void ConfigureDepartment(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Department>(entity =>
        {
            entity.HasKey(department => department.Id);
            entity.Property(department => department.Id).ValueGeneratedNever();
            entity.Property(department => department.Code).IsRequired();
            entity.Property(department => department.Name).IsRequired();
            entity.Property(department => department.Status).IsRequired();
            entity.Ignore(department => department.IsEnabled);

            // 内核动态列表按字段键的蛇形取同名列：字段 parentId ↔ 列 parent_id
            entity.Property(department => department.ParentDepartmentId).HasColumnName("parent_id");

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

    private static void ConfigureUnit(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Unit>(entity =>
        {
            entity.HasKey(unit => unit.Id);
            entity.Property(unit => unit.Id).ValueGeneratedNever();
            entity.Property(unit => unit.Code).IsRequired();
            entity.Property(unit => unit.Name).IsRequired();
            entity.Property(unit => unit.Status).IsRequired();
            entity.Ignore(unit => unit.IsEnabled);
            entity.Property(unit => unit.Rounding).HasConversion(
                rule => QuantityRounding.ToWire(rule),
                value => QuantityRounding.FromWire(value)!.Value).IsRequired();
            entity.ToTable(table => table.HasCheckConstraint("ck_unit_scale", "scale between 0 and 6"));
            entity.HasIndex(unit => new { unit.TenantId, unit.Code }).IsUnique().HasDatabaseName(UnitCodeIndex);
        });

    private static void ConfigureMaterialCategory(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<MaterialCategory>(entity =>
        {
            entity.HasKey(category => category.Id);
            entity.Property(category => category.Id).ValueGeneratedNever();
            entity.Property(category => category.Code).IsRequired();
            entity.Property(category => category.Name).IsRequired();
            entity.Ignore(category => category.EffectiveCodeSegment);

            entity.HasIndex(category => new { category.TenantId, category.Code })
                .IsUnique()
                .HasDatabaseName(MaterialCategoryCodeIndex);

            // 同一 schema 内的外键（规范 06：只禁止跨 schema）；RESTRICT：有子分类不能删
            entity.HasOne<MaterialCategory>()
                .WithMany()
                .HasForeignKey(category => category.ParentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(MaterialCategoryParentForeignKey);
            entity.HasIndex(category => category.ParentId).HasDatabaseName("ix_material_category_parent_id");
        });

    private static void ConfigureMaterial(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Material>(entity =>
        {
            entity.HasKey(material => material.Id);
            entity.Property(material => material.Id).ValueGeneratedNever();
            entity.Property(material => material.Code).IsRequired();
            entity.Property(material => material.Name).IsRequired();
            entity.Property(material => material.MaterialType).IsRequired();
            entity.Property(material => material.Status).IsRequired();

            // 同一 schema 内的外键（规范 06：只禁止跨 schema）；RESTRICT：被物料引用的分类 / 单位不能被物理删除
            entity.HasOne<MaterialCategory>()
                .WithMany()
                .HasForeignKey(material => material.CategoryId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(MaterialCategoryForeignKey);
            entity.HasOne<Unit>()
                .WithMany()
                .HasForeignKey(material => material.UomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(MaterialUnitForeignKey);
            // 默认工艺路线（F-B03）：被物料作默认路线的工艺路线不能被物理删除
            entity.HasOne<Routing>()
                .WithMany()
                .HasForeignKey(material => material.DefaultRoutingId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName(MaterialDefaultRoutingForeignKey);
            entity.HasIndex(material => material.DefaultRoutingId).HasDatabaseName("ix_material_default_routing_id");
            entity.HasIndex(material => material.CategoryId).HasDatabaseName("ix_material_category_id");
            entity.HasIndex(material => material.UomId).HasDatabaseName("ix_material_uom_id");

            // 物料唯一性只以物料编码判定（F-B03），编码在租户内唯一（docs/standards/06 §6）
            entity.HasIndex(material => new { material.TenantId, material.Code })
                .IsUnique()
                .HasDatabaseName(MaterialCodeIndex);
        });
}
