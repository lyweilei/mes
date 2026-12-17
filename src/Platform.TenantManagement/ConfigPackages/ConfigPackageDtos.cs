using System.Text.Json.Nodes;

namespace Platform.TenantManagement.ConfigPackages;

/// <summary>配置包列表项。</summary>
/// <param name="Id">配置包 ID。</param>
/// <param name="Code">包代码。</param>
/// <param name="Name">名称。</param>
/// <param name="Description">说明。</param>
/// <param name="LatestVersion">最新版本号。</param>
/// <param name="PublishedVersion">发布为行业模板的版本；未发布为空。</param>
/// <param name="UpdatedAt">最近变更时间。</param>
public sealed record ConfigPackageListItemDto(Guid Id, string Code, string Name, string? Description, int LatestVersion, int? PublishedVersion, DateTimeOffset UpdatedAt);

/// <summary>一个分区里的配置项数。</summary>
/// <param name="Code">分区代码（roles / fields / forms / views / numbering / approval / print / notifications）。</param>
/// <param name="Count">配置项数。</param>
public sealed record ConfigSectionCountDto(string Code, int Count);

/// <summary>配置包的一个版本（不含内容）。</summary>
/// <param name="Version">版本号。</param>
/// <param name="Note">版本说明。</param>
/// <param name="SourceTenantId">导出来源租户。</param>
/// <param name="SourceTenantName">导出时的租户名称。</param>
/// <param name="CreatedAt">导出时间。</param>
/// <param name="Sections">各分区的配置项数。</param>
/// <param name="WarningCount">带「不可移植」提示的配置项数（如审批节点指定了具体用户）。</param>
public sealed record ConfigPackageVersionDto(
    int Version,
    string? Note,
    Guid? SourceTenantId,
    string? SourceTenantName,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ConfigSectionCountDto> Sections,
    int WarningCount);

/// <summary>导入记录。</summary>
/// <param name="TenantId">租户。</param>
/// <param name="TenantName">租户名称。</param>
/// <param name="Version">导入的版本。</param>
/// <param name="Via"><c>manual</c> 手工导入 / <c>provision</c> 开通时导入。</param>
/// <param name="Created">新建项数。</param>
/// <param name="Updated">覆盖项数。</param>
/// <param name="AppliedAt">导入时间。</param>
public sealed record ConfigPackageApplicationDto(Guid TenantId, string? TenantName, int Version, string Via, int Created, int Updated, DateTimeOffset AppliedAt);

/// <summary>配置包详情：版本列表与最近的导入记录。</summary>
/// <param name="Id">配置包 ID。</param>
/// <param name="Code">包代码。</param>
/// <param name="Name">名称。</param>
/// <param name="Description">说明。</param>
/// <param name="LatestVersion">最新版本号。</param>
/// <param name="PublishedVersion">发布为行业模板的版本；未发布为空。</param>
/// <param name="UpdatedAt">最近变更时间。</param>
/// <param name="Versions">版本列表，新的在前。</param>
/// <param name="Applications">最近 20 条导入记录，新的在前。</param>
public sealed record ConfigPackageDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    int LatestVersion,
    int? PublishedVersion,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ConfigPackageVersionDto> Versions,
    IReadOnlyList<ConfigPackageApplicationDto> Applications);

/// <summary>把租户当前配置导出为配置包的新版本。包代码已存在则追加版本，否则新建配置包。</summary>
/// <param name="TenantId">来源租户。</param>
/// <param name="Code">包代码（小写字母、数字、连字符、下划线，字母或数字开头，至多 64 位）。</param>
/// <param name="Name">名称（新建时必填；追加版本时省略则不改）。</param>
/// <param name="Description">说明（省略则不改）。</param>
/// <param name="Note">版本说明。</param>
public sealed record ExportConfigPackageRequest(Guid? TenantId, string? Code, string? Name, string? Description, string? Note);

/// <summary>上传一份配置包文件（此前从本系统下载的包内容）作为新版本。</summary>
/// <param name="Code">包代码。</param>
/// <param name="Name">名称（新建时必填）。</param>
/// <param name="Description">说明。</param>
/// <param name="Note">版本说明。</param>
/// <param name="Content">包内容。</param>
public sealed record UploadConfigPackageRequest(string? Code, string? Name, string? Description, string? Note, JsonObject? Content);

/// <summary>差异预览 / 导入的目标。</summary>
/// <param name="TenantId">目标租户。</param>
public sealed record ConfigDiffRequest(Guid? TenantId);

/// <summary>一项配置与目标租户的差异。</summary>
/// <param name="Key">配置项键。</param>
/// <param name="Label">名称。</param>
/// <param name="Status"><c>added</c> 目标没有，将新建 / <c>changed</c> 与目标不同，将覆盖 / <c>unchanged</c> 相同，不处理 / <c>demoted</c> 目标里原来的默认项，因包里的新默认项而被降级。</param>
/// <param name="Warnings">提示（资源键）。</param>
public sealed record ConfigItemDiffDto(string Key, string Label, string Status, IReadOnlyList<string> Warnings);

/// <summary>一个分区的差异。</summary>
/// <param name="Code">分区代码。</param>
/// <param name="Added">将新建的项数。</param>
/// <param name="Changed">将覆盖的项数。</param>
/// <param name="Unchanged">相同的项数。</param>
/// <param name="Items">逐项差异。</param>
public sealed record ConfigSectionDiffDto(string Code, int Added, int Changed, int Unchanged, IReadOnlyList<ConfigItemDiffDto> Items);

/// <summary>配置包与目标租户当前配置的差异。导入只新建与覆盖，不删除目标里包没有的配置。</summary>
/// <param name="Digest">差异摘要：确认导入时带回，目标或包在预览之后变了则导入被拒绝（<c>ops.config_package.diff_stale</c>）。</param>
/// <param name="Added">将新建的项数。</param>
/// <param name="Changed">将覆盖的项数。</param>
/// <param name="Unchanged">相同的项数。</param>
/// <param name="Sections">按分区的差异。</param>
public sealed record ConfigDiffDto(string Digest, int Added, int Changed, int Unchanged, IReadOnlyList<ConfigSectionDiffDto> Sections);

/// <summary>确认导入：带上预览得到的摘要。</summary>
/// <param name="TenantId">目标租户。</param>
/// <param name="Digest">预览返回的 <see cref="ConfigDiffDto.Digest"/>。</param>
public sealed record ApplyConfigPackageRequest(Guid? TenantId, string? Digest);

/// <summary>一个分区的导入结果。</summary>
/// <param name="Code">分区代码。</param>
/// <param name="Created">新建项数。</param>
/// <param name="Updated">覆盖项数。</param>
/// <param name="Warnings">导入时的提示（<c>key</c> 配置项、<c>messageKey</c> 资源键）。</param>
public sealed record ConfigSectionApplyDto(string Code, int Created, int Updated, IReadOnlyList<ConfigApplyWarningDto> Warnings);

/// <summary>导入时的一条提示。</summary>
/// <param name="Key">配置项键。</param>
/// <param name="MessageKey">资源键。</param>
public sealed record ConfigApplyWarningDto(string Key, string MessageKey);

/// <summary>导入结果。</summary>
/// <param name="Created">新建项数。</param>
/// <param name="Updated">覆盖项数。</param>
/// <param name="Sections">按分区的结果。</param>
public sealed record ConfigApplyDto(int Created, int Updated, IReadOnlyList<ConfigSectionApplyDto> Sections);

/// <summary>发布 / 取消发布行业模板。</summary>
/// <param name="Version">发布的版本；省略取最新版本。</param>
public sealed record PublishConfigPackageRequest(int? Version);
