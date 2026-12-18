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

    /// <summary>到期后的宽限期天数，宽限期内可正常使用，期满自动停用（PRD F-O04，默认 15 天）。</summary>
    public int GraceDays { get; set; } = 15;

    /// <summary>到期前多少天提醒租户管理员（PRD F-O04：一个月，默认 30 天）。</summary>
    public int ReminderDays { get; set; } = 30;

    /// <summary>到期扫描（提醒、自动停用、补做会话下线）的间隔；0 表示不启动后台扫描（只由运营手工操作与测试直接调用）。</summary>
    public TimeSpan LifecycleSweepInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>用量采集（BE-405，短信条数、附件存储）的间隔；0 表示不启动后台采集（只由运营接口与测试直接调用）。</summary>
    public TimeSpan UsageCollectInterval { get; set; } = TimeSpan.FromHours(1);
}
