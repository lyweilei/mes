using BuildingBlocks.Errors;

namespace Platform.TenantManagement;

/// <summary>租户管理错误码（docs/standards/04 §5 ops）。</summary>
public static class TenantErrors
{
    /// <summary>统一社会信用代码已有租户使用。</summary>
    public static readonly ErrorCode CreditCodeDuplicated = new("ops.tenant.credit_code_duplicated", ErrorKind.BusinessRule);

    /// <summary>指定了配置包，但配置包能力尚未就绪或配置包不存在。</summary>
    public static readonly ErrorCode ConfigPackageUnavailable = new("ops.tenant.config_package_unavailable", ErrorKind.BusinessRule);

    /// <summary>该租户正在开通中，请稍后查看进度，不要重复提交。</summary>
    public static readonly ErrorCode ProvisionRunning = new("ops.tenant.provision_running", ErrorKind.Conflict);

    /// <summary>租户已过有效期与宽限期，不能直接开启：请先延期。</summary>
    public static readonly ErrorCode Expired = new("ops.tenant.expired", ErrorKind.BusinessRule);
}
