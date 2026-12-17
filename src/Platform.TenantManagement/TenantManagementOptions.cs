namespace Platform.TenantManagement;

/// <summary>租户管理配置（配置节 <c>Tenancy</c>）。</summary>
public sealed class TenantManagementOptions
{
    public const string SectionName = "Tenancy";

    /// <summary>所有租户必开的模块（如基础资料：租户管理员用户在其中创建）。开通时自动加入，且排在最前。</summary>
    public string[] RequiredModules { get; set; } = ["basedata"];

    /// <summary>一次开通的总时限；超时记为失败，可重试（PRD F-O01：1 分钟内完成，这里留出余量）。</summary>
    public TimeSpan ProvisionTimeout { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>开通中的心跳超时：超过它没有进展视为进程中断，重试可接管。</summary>
    public TimeSpan ProvisionStaleAfter { get; set; } = TimeSpan.FromMinutes(5);
}
