using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions.Domain;

namespace Platform.Kernel.Permissions.Persistence;

/// <summary>权限内核的租户上下文，schema <c>kernel</c>（与元数据内核同 schema，docs/standards/06 §1）。</summary>
internal sealed class PermissionsDbContext(DbContextOptions<PermissionsDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public const string SchemaName = "kernel";

    public const string RoleNameIndex = "ux_role_tenant_id_name";

    public const string PresetKeyIndex = "ux_role_tenant_id_preset_key";

    public override string Schema => SchemaName;

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<RoleUser> RoleUsers => Set<RoleUser>();

    public DbSet<RoleDataScope> RoleDataScopes => Set<RoleDataScope>();

    public DbSet<RoleFieldRule> RoleFieldRules => Set<RoleFieldRule>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(role => role.Id);
            entity.Property(role => role.Id).ValueGeneratedNever();
            entity.Property(role => role.Name).IsRequired();
            entity.Property(role => role.DefaultScope).HasConversion(scope => ScopeToStore(scope), value => ScopeFromStore(value)).IsRequired();
            entity.HasIndex(role => new { role.TenantId, role.Name }).IsUnique().HasDatabaseName(RoleNameIndex);
            entity.HasIndex(role => new { role.TenantId, role.PresetKey }).IsUnique().HasFilter("preset_key is not null").HasDatabaseName(PresetKeyIndex);
            entity.Ignore(role => role.IsPreset);
            entity.Ignore(role => role.IsAdmin);
            entity.HasMany(role => role.Permissions).WithOne().HasForeignKey(item => item.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(role => role.Users).WithOne().HasForeignKey(item => item.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(role => role.DataScopes).WithOne().HasForeignKey(item => item.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(role => role.FieldRules).WithOne().HasForeignKey(item => item.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(role => role.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(role => role.Users).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(role => role.DataScopes).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(role => role.FieldRules).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.HasKey(item => new { item.RoleId, item.PermissionCode });
            entity.Property(item => item.PermissionCode).IsRequired();
        });

        modelBuilder.Entity<RoleUser>(entity =>
        {
            entity.HasKey(item => new { item.RoleId, item.UserId });
            entity.HasIndex(item => item.UserId).HasDatabaseName("ix_role_user_user_id");
        });

        modelBuilder.Entity<RoleDataScope>(entity =>
        {
            entity.HasKey(item => new { item.RoleId, item.ObjectCode });
            entity.Property(item => item.ObjectCode).IsRequired();
            entity.Property(item => item.Scope).HasConversion(scope => ScopeToStore(scope), value => ScopeFromStore(value)).IsRequired();
        });

        modelBuilder.Entity<RoleFieldRule>(entity =>
        {
            entity.HasKey(item => new { item.RoleId, item.ObjectCode, item.FieldKey });
            entity.Property(item => item.ObjectCode).IsRequired();
            entity.Property(item => item.FieldKey).IsRequired();
            entity.Property(item => item.Access).HasConversion(access => AccessToStore(access), value => AccessFromStore(value)).IsRequired();
        });
    }

    internal static string ScopeToStore(DataScopeKind scope) => scope switch
    {
        DataScopeKind.Self => "self",
        DataScopeKind.Department => "department",
        DataScopeKind.DepartmentAndChildren => "department_and_children",
        DataScopeKind.All => "all",
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    internal static DataScopeKind ScopeFromStore(string value) => value switch
    {
        "self" => DataScopeKind.Self,
        "department" => DataScopeKind.Department,
        "department_and_children" => DataScopeKind.DepartmentAndChildren,
        "all" => DataScopeKind.All,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    internal static string AccessToStore(FieldAccessKind access) => access switch
    {
        FieldAccessKind.Hidden => "hidden",
        FieldAccessKind.ReadOnly => "readonly",
        _ => throw new ArgumentOutOfRangeException(nameof(access)),
    };

    internal static FieldAccessKind AccessFromStore(string value) => value switch
    {
        "hidden" => FieldAccessKind.Hidden,
        "readonly" => FieldAccessKind.ReadOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}
