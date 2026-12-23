using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;
using Platform.TenantManagement.Usage;

namespace Platform.TenantManagement;

/// <summary>租户管理的平台层表（<c>platform</c> schema，经 <c>SystemDbContext</c> 访问）。</summary>
internal static class TenantManagementModel
{
    public const int MaxNameLength = 100;
    public const int MaxContactNameLength = 50;
    public const int MaxContactPhoneLength = 20;
    public const int CreditCodeLength = 18;

    /// <summary>工厂代码最大长度。</summary>
    public const int MaxFactoryCodeLength = 32;
    public const int MaxPackageCodeLength = 64;
    public const int MaxDescriptionLength = 500;
    public const int MaxNoteLength = 200;

    /// <summary>有效期的上限（含宽限期的日期运算不会溢出，且远超任何合理的合同期）。</summary>
    public static readonly DateTimeOffset MaxValidUntil = new(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new TenantConfiguration());
        modelBuilder.ApplyConfiguration(new TenantProvisionStepConfiguration());
        modelBuilder.ApplyConfiguration(new ConfigPackageConfiguration());
        modelBuilder.ApplyConfiguration(new ConfigPackageVersionConfiguration());
        modelBuilder.ApplyConfiguration(new ConfigPackageApplicationConfiguration());
        modelBuilder.ApplyConfiguration(new TenantUsageDailyConfiguration());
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
            builder.Property(tenant => tenant.FactoryCode).IsRequired().HasMaxLength(MaxFactoryCodeLength);
            builder.Property(tenant => tenant.FactoryName).IsRequired().HasMaxLength(MaxNameLength);
            builder.Property(tenant => tenant.BusinessLicenseKey).HasMaxLength(300);
            builder.Property(tenant => tenant.BusinessLicenseName).HasMaxLength(200);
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
            builder.Property(tenant => tenant.Features).IsRequired().HasDefaultValueSql("'{}'");

            builder.HasIndex(tenant => tenant.AdminPhone).HasDatabaseName("ix_tenant_admin_phone");
            builder.HasIndex(tenant => tenant.FactoryCode).IsUnique().HasDatabaseName("ux_tenant_factory_code");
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

    private sealed class ConfigPackageConfiguration : IEntityTypeConfiguration<ConfigPackage>
    {
        public void Configure(EntityTypeBuilder<ConfigPackage> builder)
        {
            builder.ToTable("config_package", table => table.HasCheckConstraint(
                "ck_config_package_published_version", "published_version IS NULL OR (published_version >= 1 AND published_version <= latest_version)"));
            builder.HasKey(package => package.Id).HasName("pk_config_package");
            builder.Property(package => package.Id).ValueGeneratedNever();
            builder.Property(package => package.Code).IsRequired().HasMaxLength(MaxPackageCodeLength);
            builder.Property(package => package.Name).IsRequired().HasMaxLength(MaxNameLength);
            builder.Property(package => package.Description).HasMaxLength(MaxDescriptionLength);

            builder.HasIndex(package => package.Code).IsUnique().HasDatabaseName("ux_config_package_code");
        }
    }

    private sealed class ConfigPackageVersionConfiguration : IEntityTypeConfiguration<ConfigPackageVersion>
    {
        public void Configure(EntityTypeBuilder<ConfigPackageVersion> builder)
        {
            builder.ToTable("config_package_version", table => table.HasCheckConstraint("ck_config_package_version_version", "version >= 1"));
            builder.HasKey(version => version.Id).HasName("pk_config_package_version");
            builder.Property(version => version.Id).ValueGeneratedNever();
            builder.Property(version => version.Content).IsRequired().HasColumnType("jsonb");
            builder.Property(version => version.Summary).IsRequired().HasColumnType("jsonb");
            builder.Property(version => version.Note).HasMaxLength(MaxNoteLength);
            builder.Property(version => version.SourceTenantName).HasMaxLength(MaxNameLength);

            // 同一个包的版本号唯一：两个人同时导出，后到者撞索引，按冲突处理
            builder.HasIndex(version => new { version.PackageId, version.Version }).IsUnique().HasDatabaseName("ux_config_package_version_package_id_version");
            builder.HasOne<ConfigPackage>().WithMany().HasForeignKey(version => version.PackageId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_config_package_version_package_id");
        }
    }

    private sealed class ConfigPackageApplicationConfiguration : IEntityTypeConfiguration<ConfigPackageApplication>
    {
        public void Configure(EntityTypeBuilder<ConfigPackageApplication> builder)
        {
            builder.ToTable("config_package_application", table => table.HasCheckConstraint(
                "ck_config_package_application_via", $"via IN ('{ConfigPackageApplication.ViaManual}', '{ConfigPackageApplication.ViaProvision}')"));
            builder.HasKey(application => application.Id).HasName("pk_config_package_application");
            builder.Property(application => application.Id).ValueGeneratedNever();
            builder.Property(application => application.Via).IsRequired();

            builder.HasIndex(application => new { application.PackageId, application.AppliedAt }).HasDatabaseName("ix_config_package_application_package_id_applied_at");
            builder.HasIndex(application => new { application.TenantId, application.AppliedAt }).HasDatabaseName("ix_config_package_application_tenant_id_applied_at");
            builder.HasOne<ConfigPackage>().WithMany().HasForeignKey(application => application.PackageId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_config_package_application_package_id");
            builder.HasOne<Tenant>().WithMany().HasForeignKey(application => application.TenantId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_config_package_application_tenant_id");
        }
    }

    private sealed class TenantUsageDailyConfiguration : IEntityTypeConfiguration<TenantUsageDaily>
    {
        public void Configure(EntityTypeBuilder<TenantUsageDaily> builder)
        {
            builder.ToTable("tenant_usage_daily", table =>
            {
                table.HasCheckConstraint("ck_tenant_usage_daily_sms_count", "sms_count >= 0");
                table.HasCheckConstraint("ck_tenant_usage_daily_storage_bytes", "storage_bytes >= 0");
                table.HasCheckConstraint("ck_tenant_usage_daily_attachment_count", "attachment_count >= 0");
            });
            builder.HasKey(usage => new { usage.TenantId, usage.UsageDate }).HasName("pk_tenant_usage_daily");
            builder.Property(usage => usage.UsageDate).HasColumnType("date");
            builder.HasOne<Tenant>().WithMany().HasForeignKey(usage => usage.TenantId).OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_tenant_usage_daily_tenant_id");
        }
    }
}
