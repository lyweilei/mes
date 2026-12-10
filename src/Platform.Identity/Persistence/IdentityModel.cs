using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OpenIddict.EntityFrameworkCore.Models;
using Platform.Identity.Accounts;
using Platform.Identity.Sms;

namespace Platform.Identity.Persistence;

/// <summary>
/// 登录相关的平台层表（<c>platform</c> schema，经由 <c>SystemDbContext</c> 访问，ADR 0005 #12、ADR 0008）：
/// 登录账号、验证码请求，以及 OpenIddict 的应用、授权（即会话）、令牌、范围四张表。
/// </summary>
internal static class IdentityModel
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new TenantUserAccountConfiguration());
        modelBuilder.ApplyConfiguration(new SmsVerificationConfiguration());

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
            builder.Ignore(account => account.IsActive);

            // 全局唯一：一个手机号只属于一个租户（方案 §3.6、docs/standards/06 §6 的唯一例外）
            builder.HasIndex(account => account.Phone).IsUnique().HasDatabaseName("ux_tenant_user_account_phone");
            builder.HasIndex(account => account.UserId).IsUnique().HasDatabaseName("ux_tenant_user_account_user_id");
            builder.HasIndex(account => account.TenantId).HasDatabaseName("ix_tenant_user_account_tenant_id");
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
