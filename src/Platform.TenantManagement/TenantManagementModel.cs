using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement;

/// <summary>租户管理的平台层表（<c>platform</c> schema，经 <c>SystemDbContext</c> 访问）。</summary>
internal static class TenantManagementModel
{
    public const int MaxNameLength = 100;
    public const int MaxContactNameLength = 50;
    public const int MaxContactPhoneLength = 20;
    public const int CreditCodeLength = 18;

    /// <summary>有效期的上限（含宽限期的日期运算不会溢出，且远超任何合理的合同期）。</summary>
    public static readonly DateTimeOffset MaxValidUntil = new(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new TenantConfiguration());
        modelBuilder.ApplyConfiguration(new TenantProvisionStepConfiguration());
    }

    private sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
    {
        public void Configure(EntityTypeBuilder<Tenant> builder)
        {
            builder.ToTable("tenant", table =>
            {
                table.HasCheckConstraint("ck_tenant_kind", $"kind IN ('{TenantKinds.Trial}', '{TenantKinds.Formal}')");
                table.HasCheckConstraint("ck_tenant_status", $"status IN ('{Tenant.ActiveStatus}', '{Tenant.DisabledStatus}')");
                table.HasCheckConstraint(
                    "ck_tenant_provision_status",
                    $"provision_status IN ('{ProvisionStatuses.Pending}', '{ProvisionStatuses.Running}', '{ProvisionStatuses.Succeeded}', '{ProvisionStatuses.Failed}')");
                table.HasCheckConstraint("ck_tenant_user_limit", "user_limit >= 0");
                table.HasCheckConstraint(
                    "ck_tenant_disabled_reason",
                    $"disabled_reason IS NULL OR disabled_reason IN ('{DisableReasons.Manual}', '{DisableReasons.Expired}')");
            });
            builder.HasKey(tenant => tenant.Id).HasName("pk_tenant");
            builder.Property(tenant => tenant.Id).ValueGeneratedNever();
            builder.Property(tenant => tenant.Name).IsRequired().HasMaxLength(MaxNameLength);
            builder.Property(tenant => tenant.CreditCode).HasMaxLength(CreditCodeLength);
            builder.Property(tenant => tenant.ContactName).HasMaxLength(MaxContactNameLength);
            builder.Property(tenant => tenant.ContactPhone).HasMaxLength(MaxContactPhoneLength);
            builder.Property(tenant => tenant.AdminPhone).IsRequired();
            builder.Property(tenant => tenant.Kind).IsRequired();
            builder.Property(tenant => tenant.Status).IsRequired();
            builder.Property(tenant => tenant.ProvisionStatus).IsRequired();
            builder.Property(tenant => tenant.ProvisionError).HasMaxLength(500);
            builder.Property(tenant => tenant.DisabledReason).HasMaxLength(20);
            builder.Property(tenant => tenant.ConfigPackageCode).HasMaxLength(64);
            builder.Property(tenant => tenant.Modules).IsRequired();

            builder.HasIndex(tenant => tenant.AdminPhone).HasDatabaseName("ix_tenant_admin_phone");
            builder.HasIndex(tenant => tenant.CreditCode).IsUnique().HasFilter("credit_code IS NOT NULL").HasDatabaseName("ux_tenant_credit_code");
            // 到期扫描：只看开启的租户，按有效期定位
            builder.HasIndex(tenant => tenant.ValidUntil).HasFilter($"status = '{Tenant.ActiveStatus}'").HasDatabaseName("ix_tenant_valid_until_active");
            builder.HasIndex(tenant => tenant.CreatedAt).HasDatabaseName("ix_tenant_created_at");
        }
    }

    private sealed class TenantProvisionStepConfiguration : IEntityTypeConfiguration<TenantProvisionStep>
    {
        public void Configure(EntityTypeBuilder<TenantProvisionStep> builder)
        {
            builder.ToTable("tenant_provision_step", table => table.HasCheckConstraint(
                "ck_tenant_provision_step_status",
                $"status IN ('{StepStatuses.Pending}', '{StepStatuses.Running}', '{StepStatuses.Succeeded}', '{StepStatuses.Failed}')"));
            builder.HasKey(step => step.Id).HasName("pk_tenant_provision_step");
            builder.Property(step => step.Id).ValueGeneratedNever();
            builder.Property(step => step.Key).IsRequired().HasMaxLength(100);
            builder.Property(step => step.Status).IsRequired();
            builder.Property(step => step.Error).HasMaxLength(500);

            builder.HasIndex(step => new { step.TenantId, step.Key }).IsUnique().HasDatabaseName("ux_tenant_provision_step_tenant_id_key");
            builder.HasOne<Tenant>().WithMany().HasForeignKey(step => step.TenantId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_tenant_provision_step_tenant_id");
        }
    }
}
