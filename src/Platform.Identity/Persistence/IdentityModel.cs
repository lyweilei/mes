using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OpenIddict.EntityFrameworkCore.Models;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Identity.Sms;

namespace Platform.Identity.Persistence;

/// <summary>
/// 登录相关的平台层表（<c>platform</c> schema，经由 <c>SystemDbContext</c> 访问，ADR 0005 #12、ADR 0008）：
/// 登录账号、运营账号与平台操作日志（BE-401）、验证码请求，以及 OpenIddict 的应用、授权（即会话）、令牌、范围四张表。
/// </summary>
internal static class IdentityModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new TenantUserAccountConfiguration());
        modelBuilder.ApplyConfiguration(new SmsVerificationConfiguration());
        modelBuilder.ApplyConfiguration(new OperatorAccountConfiguration());
        modelBuilder.ApplyConfiguration(new OperatorAuditRecordConfiguration());

        // OpenIddict 实体，主键用 uuid（docs/standards/06 §4）；表名按规范改为单数蛇形、加 oidc_ 前缀以示来源
        modelBuilder.UseOpenIddict<Guid>();
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreApplication<Guid>>().ToTable("oidc_application");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreAuthorization<Guid>>().ToTable("oidc_authorization");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreScope<Guid>>().ToTable("oidc_scope");
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreToken<Guid>>().ToTable("oidc_token");
    }

    private sealed class TenantUserAccountConfiguration : IEntityTypeConfiguration<TenantUserAccount>
    {
        public void Configure(EntityTypeBuilder<TenantUserAccount> builder)
        {
            builder.ToTable("tenant_user_account", table => table.HasCheckConstraint(
                "ck_tenant_user_account_status",
                $"status IN ('{TenantUserAccount.ActiveStatus}', '{TenantUserAccount.DisabledStatus}')"));
            builder.HasKey(account => account.Id).HasName("pk_tenant_user_account");
            builder.Property(account => account.Id).ValueGeneratedNever();
            builder.Property(account => account.Phone).IsRequired();
            builder.Property(account => account.Status).IsRequired();
            builder.Property(account => account.PasswordHash).HasMaxLength(200);
            builder.Property(account => account.PasswordFailedAttempts).HasDefaultValue(0);
            builder.Property(account => account.WechatOpenId).HasMaxLength(64);
            builder.Ignore(account => account.IsActive);

            builder.HasIndex(account => new { account.TenantId, account.WechatOpenId }).IsUnique().HasFilter("wechat_open_id IS NOT NULL")
                .HasDatabaseName("ux_tenant_user_account_tenant_id_wechat_open_id");
            builder.HasIndex(account => account.WechatOpenId).HasFilter("wechat_open_id IS NOT NULL").HasDatabaseName("ix_tenant_user_account_wechat_open_id");

            // 租户内唯一：同一手机号可以同时属于不同租户，登录时靠工厂代码区分（方案 §3.6 的唯一例外已放宽）
            builder.HasIndex(account => new { account.TenantId, account.Phone }).IsUnique().HasDatabaseName("ux_tenant_user_account_tenant_id_phone");
            builder.HasIndex(account => account.Phone).HasDatabaseName("ix_tenant_user_account_phone");
            builder.HasIndex(account => account.UserId).IsUnique().HasDatabaseName("ux_tenant_user_account_user_id");
            builder.HasIndex(account => account.TenantId).HasDatabaseName("ix_tenant_user_account_tenant_id");
        }
    }

    private sealed class OperatorAccountConfiguration : IEntityTypeConfiguration<OperatorAccount>
    {
        public void Configure(EntityTypeBuilder<OperatorAccount> builder)
        {
            builder.ToTable("ops_account", table =>
            {
                table.HasCheckConstraint("ck_ops_account_status", $"status IN ('{OperatorAccount.ActiveStatus}', '{OperatorAccount.DisabledStatus}')");
                table.HasCheckConstraint("ck_ops_account_role", $"role IN ('{OperatorRoles.SuperAdmin}', '{OperatorRoles.Operator}')");
            });
            builder.HasKey(account => account.Id).HasName("pk_ops_account");
            builder.Property(account => account.Id).ValueGeneratedNever();
            builder.Property(account => account.Phone).IsRequired();
            builder.Property(account => account.Name).IsRequired().HasMaxLength(OperatorAccountStore.MaxNameLength);
            builder.Property(account => account.Role).IsRequired();
            builder.Property(account => account.PasswordHash).HasMaxLength(200);
            builder.Property(account => account.PasswordFailedAttempts).HasDefaultValue(0);
            builder.Property(account => account.Status).IsRequired();
            builder.Ignore(account => account.IsActive);

            // 只在运营账号内唯一：同一手机号可以同时是租户用户（platform.tenant_user_account）
            builder.HasIndex(account => account.Phone).IsUnique().HasDatabaseName("ux_ops_account_phone");
            builder.Property(account => account.WechatOpenId).HasMaxLength(64);
            builder.HasIndex(account => account.WechatOpenId).IsUnique().HasFilter("wechat_open_id IS NOT NULL").HasDatabaseName("ux_ops_account_wechat_open_id");
        }
    }

    private sealed class OperatorAuditRecordConfiguration : IEntityTypeConfiguration<OperatorAuditRecord>
    {
        public void Configure(EntityTypeBuilder<OperatorAuditRecord> builder)
        {
            builder.ToTable("ops_audit_log");
            builder.HasKey(record => record.Id).HasName("pk_ops_audit_log");
            builder.Property(record => record.Id).ValueGeneratedNever();
            builder.Property(record => record.Action).IsRequired().HasMaxLength(64);
            builder.Property(record => record.TargetType).HasMaxLength(64);
            builder.Property(record => record.TargetId).HasMaxLength(64);
            builder.Property(record => record.Detail).HasMaxLength(500);
            builder.Property(record => record.ClientIp).HasMaxLength(64);

            // 不建外键：日志永久保留，不随账号变化
            builder.HasIndex(record => record.OccurredAt).HasDatabaseName("ix_ops_audit_log_occurred_at");
            builder.HasIndex(record => new { record.OperatorId, record.OccurredAt }).HasDatabaseName("ix_ops_audit_log_operator_id_occurred_at");
        }
    }

    private sealed class SmsVerificationConfiguration : IEntityTypeConfiguration<SmsVerification>
    {
        public void Configure(EntityTypeBuilder<SmsVerification> builder)
        {
            builder.ToTable("sms_verification");
            builder.HasKey(verification => verification.Id).HasName("pk_sms_verification");
            builder.Property(verification => verification.Id).ValueGeneratedNever();
            builder.Property(verification => verification.Phone).IsRequired();
            builder.Property(verification => verification.ClientIp).HasMaxLength(64);
            builder.Property(verification => verification.DeviceId).HasMaxLength(64);
            builder.Ignore(verification => verification.IsSent);

            // 限流按「某维度 + 时间窗」计数；验证取同一手机号最近一条
            builder.HasIndex(verification => new { verification.Phone, verification.RequestedAt }).HasDatabaseName("ix_sms_verification_phone_requested_at");
            builder.HasIndex(verification => new { verification.ClientIp, verification.RequestedAt }).HasDatabaseName("ix_sms_verification_client_ip_requested_at");
            builder.HasIndex(verification => new { verification.DeviceId, verification.RequestedAt }).HasDatabaseName("ix_sms_verification_device_id_requested_at");
            builder.HasIndex(verification => new { verification.TenantId, verification.RequestedAt }).HasDatabaseName("ix_sms_verification_tenant_id_requested_at");
        }
    }
}
