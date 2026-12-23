namespace Platform.TenantManagement.Tenants;

/// <summary>新建租户（开通）请求（PRD F-O01）。</summary>
/// <param name="Name">企业名称。</param>
/// <param name="FactoryCode">工厂代码（必填，手工维护，全平台唯一；字母、数字、下划线、连字符，2 ~ 32 位，保存为大写）。</param>
/// <param name="FactoryName">工厂名称（必填，手工维护）。</param>
/// <param name="BusinessLicenseKey">营业执照文件键（可选，由营业执照上传接口返回）。</param>
/// <param name="BusinessLicenseName">营业执照原始文件名（随文件键一起提交）。</param>
/// <param name="CreditCode">统一社会信用代码（18 位，可选）。</param>
/// <param name="ContactName">联系人（可选）。</param>
/// <param name="ContactPhone">联系电话（可选）。</param>
/// <param name="AdminPhone">租户管理员手机号（大陆 11 位）。</param>
/// <param name="Modules">开通的模块代码；必选模块自动加入。</param>
/// <param name="UserLimit">购买的启用用户数。</param>
/// <param name="ConfigPackageCode">行业配置包代码（可选）。</param>
/// <param name="Kind"><c>trial</c> 试用 / <c>formal</c> 正式，缺省正式。</param>
/// <param name="ValidFrom">有效期开始，缺省当前时间。</param>
/// <param name="ValidUntil">有效期结束。</param>
public sealed record CreateTenantRequest(
    string? Name,
    string? FactoryCode,
    string? FactoryName,
    string? BusinessLicenseKey,
    string? BusinessLicenseName,
    string? CreditCode,
    string? ContactName,
    string? ContactPhone,
    string? AdminPhone,
    IReadOnlyList<string>? Modules,
    int? UserLimit,
    string? ConfigPackageCode,
    string? Kind,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidUntil);

/// <summary>开通步骤。</summary>
/// <param name="Key"><c>module:{模块代码}</c> 或 <c>config_package</c>。</param>
/// <param name="Status"><c>pending</c> / <c>running</c> / <c>succeeded</c> / <c>failed</c>。</param>
/// <param name="Error">失败原因。</param>
/// <param name="FinishedAt">完成时间。</param>
public sealed record TenantProvisionStepDto(string Key, string Status, string? Error, DateTimeOffset? FinishedAt);

/// <summary>租户。</summary>
/// <param name="Id">租户 ID。</param>
/// <param name="Name">企业名称。</param>
/// <param name="FactoryCode">工厂代码。</param>
/// <param name="FactoryName">工厂名称。</param>
/// <param name="BusinessLicenseName">营业执照文件名；没有上传为空。</param>
/// <param name="CreditCode">统一社会信用代码。</param>
/// <param name="ContactName">联系人。</param>
/// <param name="ContactPhone">联系电话。</param>
/// <param name="AdminPhone">管理员手机号。</param>
/// <param name="Kind">试用 / 正式。</param>
/// <param name="UserLimit">购买用户数。</param>
/// <param name="Modules">开通的模块。</param>
/// <param name="ConfigPackageCode">配置包。</param>
/// <param name="ValidFrom">有效期开始。</param>
/// <param name="ValidUntil">有效期结束。</param>
/// <param name="Status"><c>active</c> / <c>disabled</c>。</param>
/// <param name="ProvisionStatus"><c>pending</c> / <c>running</c> / <c>succeeded</c> / <c>failed</c>。</param>
/// <param name="ProvisionError">最近一次开通失败的原因。</param>
/// <param name="ProvisionedAt">开通完成时间。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="Steps">开通进度（按执行顺序）。</param>
/// <param name="GraceEndsAt">宽限期截止时间（有效期 + 宽限期）；开启的租户过此时间自动停用（PRD F-O04）。</param>
/// <param name="DisabledAt">停用时间；开启状态为空。</param>
/// <param name="DisabledReason">停用原因：<c>manual</c> 运营手工 / <c>expired</c> 到期自动；开启状态为空。</param>
/// <param name="Features">已开启的功能开关键（BE-403）。</param>
public sealed record TenantDto(
    Guid Id,
    string Name,
    string FactoryCode,
    string FactoryName,
    string? BusinessLicenseName,
    string? CreditCode,
    string? ContactName,
    string? ContactPhone,
    string AdminPhone,
    string Kind,
    int UserLimit,
    IReadOnlyList<string> Modules,
    string? ConfigPackageCode,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidUntil,
    string Status,
    string ProvisionStatus,
    string? ProvisionError,
    DateTimeOffset? ProvisionedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<TenantProvisionStepDto> Steps,
    DateTimeOffset GraceEndsAt,
    DateTimeOffset? DisabledAt,
    string? DisabledReason,
    IReadOnlyList<string> Features);

/// <summary>租户列表项（不含步骤）。</summary>
/// <param name="Id">租户 ID。</param>
/// <param name="Name">企业名称。</param>
/// <param name="FactoryCode">工厂代码。</param>
/// <param name="FactoryName">工厂名称。</param>
/// <param name="AdminPhone">管理员手机号。</param>
/// <param name="Kind">试用 / 正式。</param>
/// <param name="UserLimit">购买用户数。</param>
/// <param name="Modules">开通的模块。</param>
/// <param name="ValidUntil">有效期结束。</param>
/// <param name="Status">开启 / 停用。</param>
/// <param name="ProvisionStatus">开通状态。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="GraceEndsAt">宽限期截止时间。</param>
/// <param name="DisabledReason">停用原因；开启状态为空。</param>
public sealed record TenantListItemDto(
    Guid Id,
    string Name,
    string FactoryCode,
    string FactoryName,
    string AdminPhone,
    string Kind,
    int UserLimit,
    IReadOnlyList<string> Modules,
    DateTimeOffset ValidUntil,
    string Status,
    string ProvisionStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset GraceEndsAt,
    string? DisabledReason);

/// <summary>营业执照上传结果：把 <see cref="Key"/> 与 <see cref="FileName"/> 放进新建租户请求。</summary>
/// <param name="Key">对象存储键。</param>
/// <param name="FileName">原始文件名。</param>
public sealed record BusinessLicenseUploaded(string Key, string FileName);

/// <summary>营业执照下载地址（预签名，短时有效）。</summary>
/// <param name="Url">下载地址。</param>
/// <param name="FileName">原始文件名。</param>
public sealed record BusinessLicenseLink(string Url, string FileName);

/// <summary>延期请求（PRD F-O04：运营可手工延期）。</summary>
/// <param name="ValidUntil">新的有效期结束时间，必须晚于当前有效期。</param>
public sealed record ExtendTenantRequest(DateTimeOffset? ValidUntil);

/// <summary>可开通的模块。</summary>
/// <param name="Code">模块代码。</param>
/// <param name="Required">是否必选（自动开通）。</param>
public sealed record AvailableModuleDto(string Code, bool Required);

/// <summary>设置租户开通的模块（PRD F-O02）。整体替换：必选模块自动保留；去掉的模块数据保留，重新开通后可继续使用。</summary>
/// <param name="Modules">开通的模块代码。</param>
public sealed record UpdateTenantModulesRequest(IReadOnlyList<string>? Modules);

/// <summary>设置租户的功能开关（PRD F-O02）。整体替换。</summary>
/// <param name="Features">开启的功能开关键：小写字母开头，由小写字母、数字、下划线、点组成，最长 64 位。</param>
public sealed record UpdateTenantFeaturesRequest(IReadOnlyList<string>? Features);

/// <summary>调整租户购买的启用用户数（PRD F-O02）。调到已启用人数以下不动现有用户，只是在降回上限以内前不能新增或启用用户。</summary>
/// <param name="UserLimit">新的购买用户数，1 ~ 100000。</param>
public sealed record UpdateTenantUserLimitRequest(int? UserLimit);

/// <summary>单个租户补齐预置数据失败的原因。</summary>
public sealed record SyncInitDataFailure(Guid TenantId, string Error);

/// <summary>批量补齐预置数据的结果：<c>Total</c> 为已开通的租户数。</summary>
public sealed record SyncInitDataResult(int Total, int Succeeded, IReadOnlyList<SyncInitDataFailure> Failures);
