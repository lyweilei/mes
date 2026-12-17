using BuildingBlocks.Errors;

namespace Platform.Kernel.Errors;

/// <summary>租户可用范围错误码（docs/standards/04 §5 tenant）。</summary>
public static class TenantAccessErrors
{
    /// <summary>租户没有开通该功能模块（PRD F-O02：未开通的模块接口拒绝访问）。</summary>
    public static readonly ErrorCode ModuleNotEnabled = new("tenant.module.not_enabled", ErrorKind.Forbidden);
}
