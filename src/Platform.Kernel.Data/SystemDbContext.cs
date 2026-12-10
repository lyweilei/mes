using Microsoft.EntityFrameworkCore;

namespace Platform.Kernel.Data;

/// <summary>
/// 平台级上下文（方案 §3.3「必须留的后门」）：使用 <c>erp_platform</c> 角色（BYPASSRLS），默认 schema 为 <c>platform</c>。
/// 只允许注入到标注 <see cref="PlatformOperationAttribute"/> 的类（登录链路、租户开通、跨租户统计），由架构测试强制（T4）。
/// </summary>
/// <remarks>
/// 不挂租户拦截器、不加租户过滤器：它看得到所有租户的数据，使用它的代码属于高风险改动（docs/standards/02 §5）。
/// 平台层实体由 <c>Platform.Identity</c>、<c>Platform.TenantManagement</c> 通过 <see cref="SystemModelConfiguration"/> 登记。
/// </remarks>
public sealed class SystemDbContext(DbContextOptions<SystemDbContext> options, IEnumerable<SystemModelConfiguration> configurations)
    : DbContext(options)
{
    /// <summary>平台层 schema（docs/standards/06 §1）。</summary>
    public const string Schema = "platform";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        foreach (var configuration in configurations)
        {
            configuration.Configure(modelBuilder);
        }
    }
}

/// <summary>向 <see cref="SystemDbContext"/> 登记平台层实体配置。以单例注册；模型在首次使用时构建并缓存。</summary>
/// <param name="Configure">实体配置，如 <c>builder =&gt; builder.ApplyConfigurationsFromAssembly(...)</c>。</param>
public sealed record SystemModelConfiguration(Action<ModelBuilder> Configure);
