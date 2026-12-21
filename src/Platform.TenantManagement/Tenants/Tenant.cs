namespace Platform.TenantManagement.Tenants;

/// <summary>租户类型：试用或正式（PRD F-O01）。</summary>
public static class TenantKinds
{
    public const string Trial = "trial";
    public const string Formal = "formal";

    public static IReadOnlyList<string> All { get; } = [Trial, Formal];
}

/// <summary>租户被停用的原因（BE-404）。</summary>
public static class DisableReasons
{
    /// <summary>运营在后台手工停用。</summary>
    public const string Manual = "manual";

    /// <summary>有效期届满且宽限期已满，系统自动停用（PRD F-O04）。</summary>
    public const string Expired = "expired";
}

/// <summary>开通进度状态。</summary>
public static class ProvisionStatuses
{
    /// <summary>已建记录，尚未开始。</summary>
    public const string Pending = "pending";

    /// <summary>开通中。</summary>
    public const string Running = "running";

    /// <summary>开通完成。</summary>
    public const string Succeeded = "succeeded";

    /// <summary>某一步失败，可重试。</summary>
    public const string Failed = "failed";
}

/// <summary>
/// 租户记录（<c>platform.tenant</c>，平台层，经 <c>SystemDbContext</c> 访问）。租户只有开启 / 停用两种状态（PRD §10）；
/// 开通进度是另一回事（<see cref="ProvisionStatus"/>），开通完成之前不对外使用。
/// </summary>
internal sealed class Tenant
{
    public const string ActiveStatus = "active";
    public const string DisabledStatus = "disabled";

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>工厂代码（开通时手工填写，全平台唯一，大写）：同一手机号属于多个租户时，登录靠它区分。</summary>
    public string FactoryCode { get; set; } = string.Empty;

    /// <summary>工厂名称（开通时手工填写）。</summary>
    public string FactoryName { get; set; } = string.Empty;

    /// <summary>营业执照文件的对象存储键（可选）；文件经运营后台上传，只存键与原始文件名。</summary>
    public string? BusinessLicenseKey { get; set; }

    /// <summary>营业执照的原始文件名。</summary>
    public string? BusinessLicenseName { get; set; }

    /// <summary>统一社会信用代码（可选，填写时全平台唯一）。</summary>
    public string? CreditCode { get; set; }

    public string? ContactName { get; set; }

    public string? ContactPhone { get; set; }

    /// <summary>开通时填写的管理员手机号（历史记录，换绑后不更新、不占号；唯一性由登录账号表保证）。</summary>
    public string AdminPhone { get; set; } = string.Empty;

    /// <summary><see cref="TenantKinds"/>。</summary>
    public string Kind { get; set; } = TenantKinds.Formal;

    /// <summary>购买的启用用户数上限（PRD F-O02）。</summary>
    public int UserLimit { get; set; }

    /// <summary>开通的模块代码（含必选模块）。</summary>
    public string[] Modules { get; set; } = [];

    /// <summary>已开启的功能开关键（BE-403，按租户灰度新功能，与收费无关）。</summary>
    public string[] Features { get; set; } = [];

    /// <summary>行业配置包代码（BE-406）；可空。</summary>
    public string? ConfigPackageCode { get; set; }

    public DateTimeOffset ValidFrom { get; set; }

    public DateTimeOffset ValidUntil { get; set; }

    /// <summary><see cref="ActiveStatus"/> / <see cref="DisabledStatus"/>。</summary>
    public string Status { get; set; } = ActiveStatus;

    /// <summary>停用时间；开启状态为空（BE-404）。</summary>
    public DateTimeOffset? DisabledAt { get; set; }

    /// <summary><see cref="DisableReasons"/>；开启状态为空。</summary>
    public string? DisabledReason { get; set; }

    /// <summary>停用后全部会话下线完成的时间；停用时置空、下线成功后写入，空表示还要（重新）下线（BE-404，下线失败可由扫描补做）。</summary>
    public DateTimeOffset? SessionsRevokedAt { get; set; }

    /// <summary>已为这个有效期发过到期提醒：消息发出之后才记下当时的有效期。延期后有效期变了，下一轮到期前会再提醒一次（BE-404）。</summary>
    public DateTimeOffset? ExpiryRemindedFor { get; set; }

    /// <summary>某个实例正在发送到期提醒的认领时间；超过认领时限仍未完成（进程中断）则视为失效，可被重新认领。发送完成或失败后清空（BE-404）。</summary>
    public DateTimeOffset? ExpiryReminderClaimedAt { get; set; }

    /// <summary><see cref="ProvisionStatuses"/>。</summary>
    public string ProvisionStatus { get; set; } = ProvisionStatuses.Pending;

    /// <summary>最近一次失败的原因（错误码或异常类型，不含内部细节）。</summary>
    public string? ProvisionError { get; set; }

    public DateTimeOffset? ProvisionedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>最近一次变更；开通中兼作心跳，超时未更新视为中断，允许重试接管。</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>开通步骤的状态。</summary>
public static class StepStatuses
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
}

/// <summary>开通步骤（<c>platform.tenant_provision_step</c>）：每个开通模块一步，外加配置包一步。重试只执行未成功的步骤。</summary>
internal sealed class TenantProvisionStep
{
    public const string ModulePrefix = "module:";
    public const string ConfigPackageKey = "config_package";

    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    /// <summary><c>module:{模块代码}</c> 或 <see cref="ConfigPackageKey"/>。</summary>
    public string Key { get; set; } = string.Empty;

    public int Sequence { get; set; }

    public string Status { get; set; } = StepStatuses.Pending;

    public string? Error { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }
}
