using BuildingBlocks.Errors;

namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 租户开通时导入行业配置包（PRD F-O01：字段、表单、编码规则、审批流、角色、打印模板）的扩展点。
/// 配置包的导出、版本与导入由 BE-406 实现并注册；此前没有实现，开通时指定配置包会被拒绝（<c>ops.tenant.config_package_unavailable</c>）。
/// </summary>
public interface ITenantConfigPackageApplier
{
    /// <summary>配置包是否存在且可用。</summary>
    Task<bool> ExistsAsync(string packageCode, CancellationToken cancellationToken);

    /// <summary>
    /// 把配置包导入租户。调用方已把租户上下文设为目标租户；必须幂等（开通失败重试时会再次调用，不得产生重复数据）。
    /// </summary>
    Task<Result> ApplyAsync(Guid tenantId, string packageCode, CancellationToken cancellationToken);
}
