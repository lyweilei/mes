namespace Platform.TenantManagement.ConfigPackages;

/// <summary>
/// 配置包（<c>platform.config_package</c>，平台层）：以租户配置导出的一份可重复导入的配置（PRD F-O05）。
/// 包是一条线，每次导出追加一个版本；发布为行业模板时指定其中一个版本，开通租户选用模板时导入的就是这个版本。
/// </summary>
internal sealed class ConfigPackage
{
    public Guid Id { get; set; }

    /// <summary>包代码，全平台唯一，租户开通时按它选用模板。</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>已有的最大版本号（从 1 递增）；新导出的版本为它加 1。</summary>
    public int LatestVersion { get; set; }

    /// <summary>发布为行业模板的版本；空表示未发布，不能在开通租户时选用。</summary>
    public int? PublishedVersion { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>配置包的一个版本（<c>platform.config_package_version</c>）：内容不可修改，要改就导出新版本。</summary>
internal sealed class ConfigPackageVersion
{
    public Guid Id { get; set; }

    public Guid PackageId { get; set; }

    public int Version { get; set; }

    /// <summary>包内容的 JSON 格式版本（<c>ConfigPackageFormat</c>），不是包的版本号。</summary>
    public int FormatVersion { get; set; }

    /// <summary>包内容（jsonb）：<c>{ formatVersion, sections: { 分区代码: [ { key, label, content, warnings } ] } }</c>。不含任何业务数据。</summary>
    public string Content { get; set; } = "{}";

    /// <summary>各分区的配置项数（jsonb：<c>{ "roles": 3, ... }</c>），列表与详情不必解析整个内容。</summary>
    public string Summary { get; set; } = "{}";

    /// <summary>带「不可移植」提示的配置项数。</summary>
    public int WarningCount { get; set; }

    public string? Note { get; set; }

    /// <summary>从哪个租户导出（上传导入的包为空）。</summary>
    public Guid? SourceTenantId { get; set; }

    public string? SourceTenantName { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>配置包导入租户的记录（<c>platform.config_package_application</c>）：哪个租户、哪个版本、谁、何时、改了多少。</summary>
internal sealed class ConfigPackageApplication
{
    public const string ViaManual = "manual";
    public const string ViaProvision = "provision";

    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid PackageId { get; set; }

    public int Version { get; set; }

    /// <summary>手工导入的运营账号；开通时导入为空。</summary>
    public Guid? AppliedBy { get; set; }

    public string Via { get; set; } = ViaManual;

    public int Created { get; set; }

    public int Updated { get; set; }

    public DateTimeOffset AppliedAt { get; set; }
}
