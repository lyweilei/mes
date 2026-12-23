using BuildingBlocks.Errors;

namespace Platform.TenantManagement;

/// <summary>租户管理错误码（docs/standards/04 §5 ops）。</summary>
public static class TenantErrors
{
    /// <summary>统一社会信用代码已有租户使用。</summary>
    public static readonly ErrorCode CreditCodeDuplicated = new("ops.tenant.credit_code_duplicated", ErrorKind.BusinessRule);

    /// <summary>工厂代码已有租户使用。</summary>
    public static readonly ErrorCode FactoryCodeDuplicated = new("ops.tenant.factory_code_duplicated", ErrorKind.BusinessRule);

    /// <summary>营业执照文件缺失、类型不支持或超过大小上限。</summary>
    public static readonly ErrorCode LicenseFileInvalid = new("ops.tenant.license_file_invalid", ErrorKind.BusinessRule);

    /// <summary>指定了配置包，但配置包能力尚未就绪或配置包不存在。</summary>
    public static readonly ErrorCode ConfigPackageUnavailable = new("ops.tenant.config_package_unavailable", ErrorKind.BusinessRule);

    /// <summary>该租户正在开通中，请稍后查看进度，不要重复提交。</summary>
    public static readonly ErrorCode ProvisionRunning = new("ops.tenant.provision_running", ErrorKind.Conflict);

    /// <summary>租户开通尚未完成：不能调整模块（开通失败请先重试开通）。</summary>
    public static readonly ErrorCode NotReady = new("ops.tenant.not_ready", ErrorKind.BusinessRule);

    /// <summary>租户已过有效期与宽限期，不能直接开启：请先延期。</summary>
    public static readonly ErrorCode Expired = new("ops.tenant.expired", ErrorKind.BusinessRule);
}

/// <summary>配置包错误码（docs/standards/04 §5 ops）。</summary>
public static class ConfigPackageErrors
{
    /// <summary>配置包的格式版本高于本系统能读取的版本，或内容不是合法的配置包。</summary>
    public static readonly ErrorCode VersionIncompatible = new("ops.config_package.version_incompatible", ErrorKind.BusinessRule);

    /// <summary>包代码已被另一个配置包使用。</summary>
    public static readonly ErrorCode CodeDuplicated = new("ops.config_package.code_duplicated", ErrorKind.Conflict);

    /// <summary>预览之后租户的配置或包的内容变了：差异已过期，请重新预览后再确认。</summary>
    public static readonly ErrorCode DiffStale = new("ops.config_package.diff_stale", ErrorKind.Conflict);

    /// <summary>租户还没有开通完成，不能导入配置包。</summary>
    public static readonly ErrorCode TenantNotReady = new("ops.config_package.tenant_not_ready", ErrorKind.BusinessRule);
}
