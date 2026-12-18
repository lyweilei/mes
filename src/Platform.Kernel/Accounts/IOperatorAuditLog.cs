namespace Platform.Kernel.Accounts;

/// <summary>
/// 一条平台操作日志（PRD F-A08：运营后台的登录与所有操作永久保留）。不记手机号、验证码等敏感信息；
/// <see cref="Detail"/> 只放给人看的简要说明（如停用原因、延期天数）。
/// </summary>
/// <param name="Action">动作代码，如 <see cref="OperatorAuditActions.Login"/>。</param>
/// <param name="TargetType">操作对象类型，如 <c>operator_account</c>、<c>tenant</c>；登录等没有对象的为空。</param>
/// <param name="TargetId">操作对象标识（文本，兼容各类对象）。</param>
/// <param name="Detail">补充说明。</param>
public sealed record OperatorAuditEntry(string Action, string? TargetType = null, string? TargetId = null, string? Detail = null);

/// <summary>平台操作日志的动作代码。租户开通、延期、停用等动作由各自任务追加。</summary>
public static class OperatorAuditActions
{
    public const string Login = "login";
    public const string AccountCreate = "account.create";
    public const string AccountEnable = "account.enable";
    public const string AccountDisable = "account.disable";

    /// <summary>新建租户（开通）。</summary>
    public const string TenantCreate = "tenant.create";

    /// <summary>重试租户开通。</summary>
    public const string TenantProvisionRetry = "tenant.provision_retry";

    /// <summary>延长租户有效期（BE-404）。</summary>
    public const string TenantExtend = "tenant.extend";

    /// <summary>运营手工停用租户（BE-404）。</summary>
    public const string TenantDisable = "tenant.disable";

    /// <summary>运营重新开启租户（BE-404）。</summary>
    public const string TenantEnable = "tenant.enable";

    /// <summary>宽限期满，系统自动停用租户（BE-404，操作人为空）。</summary>
    public const string TenantAutoDisable = "tenant.auto_disable";

    /// <summary>调整租户开通的模块（BE-403）。</summary>
    public const string TenantModulesUpdate = "tenant.modules_update";

    /// <summary>对已开通的租户重新执行模块的开通钩子，补齐新版本新增的预置数据。</summary>
    public const string TenantInitDataSync = "tenant.init_data_sync";

    /// <summary>调整租户的功能开关（BE-403）。</summary>
    public const string TenantFeaturesUpdate = "tenant.features_update";

    /// <summary>调整租户购买的启用用户数。</summary>
    public const string TenantUserLimitUpdate = "tenant.user_limit_update";

    /// <summary>把租户当前配置导出为配置包的一个版本（BE-406）。</summary>
    public const string ConfigPackageExport = "config_package.export";

    /// <summary>上传导入一份配置包文件，作为新版本（BE-406）。</summary>
    public const string ConfigPackageUpload = "config_package.upload";

    /// <summary>把配置包的某个版本导入租户（BE-406）。</summary>
    public const string ConfigPackageApply = "config_package.apply";

    /// <summary>发布配置包的某个版本为行业模板（BE-406）。</summary>
    public const string ConfigPackagePublish = "config_package.publish";

    /// <summary>取消行业模板发布（BE-406）。</summary>
    public const string ConfigPackageUnpublish = "config_package.unpublish";
}

/// <summary>
/// 平台操作日志的写入入口（实现在 <c>Platform.Identity</c>）。运营后台的所有写操作（租户开通、延期、停用、配置包发布……）都应经由它留痕；
/// 日志表只追加、不提供修改与删除。放在内核，运营侧各任务只依赖抽象。
/// </summary>
public interface IOperatorAuditLog
{
    /// <summary>以指定运营账号的名义写一条日志，独立事务。<paramref name="operatorId"/> 为空表示系统动作。客户端地址取自当前请求。</summary>
    Task WriteAsync(Guid? operatorId, OperatorAuditEntry entry, CancellationToken cancellationToken);
}
