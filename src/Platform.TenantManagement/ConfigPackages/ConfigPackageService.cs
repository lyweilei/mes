using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.ConfigPackages;

/// <summary>
/// 配置包管理（BE-406，PRD F-O05）：导出租户配置为版本、上传包文件、导入前差异对比、确认后应用、发布为行业模板。
/// 包与版本在平台层（<c>platform</c> schema，经 <c>SystemDbContext</c>）；读写租户配置时为目标租户另开作用域，租户上下文设为该租户，
/// 由内核各能力自己的分区（<see cref="IConfigPackageSection"/>）在租户的 RLS 保护下读写——这里不直接碰任何租户表。
/// </summary>
[PlatformOperation]
internal sealed partial class ConfigPackageService(
    SystemDbContext db,
    IServiceScopeFactory scopeFactory,
    IOperatorAuditLog audit,
    TimeProvider timeProvider)
{
    public const string TargetType = "config_package";
    private const string UniqueViolation = "23505";
    private const int RecentApplications = 20;

    public async Task<IReadOnlyList<ConfigPackageListItemDto>> ListAsync(bool templatesOnly, CancellationToken cancellationToken)
    {
        var query = db.Set<ConfigPackage>().AsNoTracking();
        if (templatesOnly)
        {
            query = query.Where(package => package.PublishedVersion != null);
        }

        var rows = await query.OrderBy(package => package.Code).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(package => new ConfigPackageListItemDto(
            package.Id, package.Code, package.Name, package.Description, package.LatestVersion, package.PublishedVersion, package.UpdatedAt))];
    }

    public async Task<Result<ConfigPackageDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var package = await db.Set<ConfigPackage>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return AppError.NotFound();
        }

        // 版本列表不取内容（可能很大），只取摘要
        var versions = await db.Set<ConfigPackageVersion>().AsNoTracking()
            .Where(item => item.PackageId == id)
            .OrderByDescending(item => item.Version)
            .Select(item => new { item.Version, item.Note, item.SourceTenantId, item.SourceTenantName, item.CreatedAt, item.Summary, item.WarningCount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var applications = await (
            from application in db.Set<ConfigPackageApplication>().AsNoTracking()
            where application.PackageId == id
            join tenant in db.Set<Tenant>().AsNoTracking() on application.TenantId equals tenant.Id into tenants
            from tenant in tenants.DefaultIfEmpty()
            orderby application.AppliedAt descending
            select new ConfigPackageApplicationDto(
                application.TenantId, tenant == null ? null : tenant.Name, application.Version, application.Via, application.Created, application.Updated, application.AppliedAt))
            .Take(RecentApplications).ToListAsync(cancellationToken).ConfigureAwait(false);

        return new ConfigPackageDto(
            package.Id,
            package.Code,
            package.Name,
            package.Description,
            package.LatestVersion,
            package.PublishedVersion,
            package.UpdatedAt,
            [.. versions.Select(item => new ConfigPackageVersionDto(
                item.Version, item.Note, item.SourceTenantId, item.SourceTenantName, item.CreatedAt, SectionCounts(item.Summary), item.WarningCount))],
            applications);
    }

    /// <summary>某个版本的原始 JSON（下载用）。</summary>
    public async Task<Result<string>> GetContentAsync(Guid id, int version, CancellationToken cancellationToken)
    {
        var content = await db.Set<ConfigPackageVersion>().AsNoTracking()
            .Where(item => item.PackageId == id && item.Version == version)
            .Select(item => item.Content)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return content is null ? AppError.NotFound() : content;
    }

    public async Task<Result<ConfigPackageDto>> ExportAsync(Guid actorId, ExportConfigPackageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = ValidateIdentity(request.Code, request.Name, request.Description, request.Note);
        if (request.TenantId is null)
        {
            errors.Add(FieldError.Validation("tenantId", "validation.required"));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.TenantId!.Value, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return AppError.NotFound();
        }

        if (tenant.ProvisionStatus != ProvisionStatuses.Succeeded)
        {
            return ConfigPackageErrors.TenantNotReady;
        }

        PackageContent content;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant.Id, null);
            content = await ConfigPackageEngine.ExportAsync(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
        }

        var saved = await SaveVersionAsync(actorId, request.Code!.Trim(), request.Name, request.Description, request.Note, content, tenant.Id, tenant.Name, cancellationToken).ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.ConfigPackageExport, TargetType, saved.Value.Id.ToString(), $"code={saved.Value.Code}; version={saved.Value.LatestVersion}; items={content.ItemCount}; tenant={tenant.Id}"),
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(saved.Value.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ConfigPackageDto>> UploadAsync(Guid actorId, UploadConfigPackageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = ValidateIdentity(request.Code, request.Name, request.Description, request.Note);
        if (request.Content is null)
        {
            errors.Add(FieldError.Validation("content", "validation.required"));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var content = PackageContent.Parse(request.Content);
        if (content is null || content.FormatVersion < 1 || content.FormatVersion > ConfigPackageFormat.Current)
        {
            return ConfigPackageErrors.VersionIncompatible;
        }

        var saved = await SaveVersionAsync(actorId, request.Code!.Trim(), request.Name, request.Description, request.Note, content, null, null, cancellationToken).ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.ConfigPackageUpload, TargetType, saved.Value.Id.ToString(), $"code={saved.Value.Code}; version={saved.Value.LatestVersion}; items={content.ItemCount}"),
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(saved.Value.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ConfigDiffDto>> DiffAsync(Guid id, int version, ConfigDiffRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var prepared = await PrepareAsync(id, version, request.TenantId, cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(prepared.Value.Tenant.Id, null);
        if (!ConfigPackageEngine.IsConsistent(scope.ServiceProvider, prepared.Value.Content))
        {
            return ConfigPackageErrors.VersionIncompatible;
        }

        var (diff, _) = await ConfigPackageEngine.DiffAsync(scope.ServiceProvider, prepared.Value.Content, cancellationToken).ConfigureAwait(false);
        return diff;
    }

    /// <summary>确认后导入：摘要与此刻重新算出的不符（目标或包在预览后变了）则拒绝，要求重新预览。</summary>
    public async Task<Result<ConfigApplyDto>> ApplyAsync(Guid actorId, Guid id, int version, ApplyConfigPackageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Digest))
        {
            return AppError.Validation(FieldError.Validation("digest", "validation.required"));
        }

        var prepared = await PrepareAsync(id, version, request.TenantId, cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        var (tenant, content) = prepared.Value;
        Result<ConfigApplyDto> applied;
        var completed = new List<ConfigSectionApplyDto>();
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant.Id, null);
            if (!ConfigPackageEngine.IsConsistent(scope.ServiceProvider, content))
            {
                return ConfigPackageErrors.VersionIncompatible;
            }

            var (diff, toApply) = await ConfigPackageEngine.DiffAsync(scope.ServiceProvider, content, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(diff.Digest, request.Digest.Trim(), StringComparison.Ordinal))
            {
                return ConfigPackageErrors.DiffStale;
            }

            applied = await ConfigPackageEngine.ApplyAsync(
                scope.ServiceProvider, toApply, new ConfigApplyContext(actorId, timeProvider.GetUtcNow()), completed, cancellationToken).ConfigureAwait(false);
        }

        if (applied.IsFailure)
        {
            // 之前已提交的分区不会回滚：照样留下导入记录与操作日志，才知道是谁改了什么
            if (completed.Count > 0)
            {
                var partial = new ConfigApplyDto(completed.Sum(item => item.Created), completed.Sum(item => item.Updated), completed);
                await RecordApplicationAsync(id, version, tenant.Id, actorId, ConfigPackageApplication.ViaManual, partial, cancellationToken).ConfigureAwait(false);
            }

            await audit.WriteAsync(
                actorId,
                new OperatorAuditEntry(OperatorAuditActions.ConfigPackageApply, TargetType, id.ToString(), $"version={version}; tenant={tenant.Id}; failed={applied.Error.Code.Code}; committed_sections={string.Join(',', completed.Select(item => item.Code))}"),
                cancellationToken).ConfigureAwait(false);
            return applied.Error;
        }

        await RecordApplicationAsync(id, version, tenant.Id, actorId, ConfigPackageApplication.ViaManual, applied.Value, cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.ConfigPackageApply, TargetType, id.ToString(), $"version={version}; tenant={tenant.Id}; created={applied.Value.Created}; updated={applied.Value.Updated}"),
            cancellationToken).ConfigureAwait(false);
        return applied;
    }

    public async Task<Result<ConfigPackageDto>> PublishAsync(Guid actorId, Guid id, PublishConfigPackageRequest? request, CancellationToken cancellationToken)
    {
        var package = await db.Set<ConfigPackage>().SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return AppError.NotFound();
        }

        var version = request?.Version ?? package.LatestVersion;
        if (!await db.Set<ConfigPackageVersion>().AnyAsync(item => item.PackageId == id && item.Version == version, cancellationToken).ConfigureAwait(false))
        {
            return AppError.NotFound($"版本 {version} 不存在");
        }

        package.PublishedVersion = version;
        package.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(
            actorId, new OperatorAuditEntry(OperatorAuditActions.ConfigPackagePublish, TargetType, id.ToString(), $"code={package.Code}; version={version}"), cancellationToken).ConfigureAwait(false);
        return await GetAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<ConfigPackageDto>> UnpublishAsync(Guid actorId, Guid id, CancellationToken cancellationToken)
    {
        var package = await db.Set<ConfigPackage>().SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return AppError.NotFound();
        }

        package.PublishedVersion = null;
        package.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(
            actorId, new OperatorAuditEntry(OperatorAuditActions.ConfigPackageUnpublish, TargetType, id.ToString(), $"code={package.Code}"), cancellationToken).ConfigureAwait(false);
        return await GetAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>已发布为行业模板的包是否存在（开通租户时选用，BE-402）。</summary>
    public Task<bool> TemplateExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Set<ConfigPackage>().AsNoTracking().AnyAsync(package => package.Code == code && package.PublishedVersion != null, cancellationToken);

    /// <summary>
    /// 开通租户时导入行业模板的已发布版本。<paramref name="services"/> 是调用方已设好租户上下文的作用域。幂等：
    /// 只处理与目标不同的项，重试时已导入的项没有差异，不会重复。
    /// </summary>
    public async Task<Result> ApplyTemplateAsync(IServiceProvider services, Guid tenantId, string code, CancellationToken cancellationToken)
    {
        var package = await db.Set<ConfigPackage>().AsNoTracking().SingleOrDefaultAsync(item => item.Code == code && item.PublishedVersion != null, cancellationToken).ConfigureAwait(false);
        if (package is null)
        {
            return TenantErrors.ConfigPackageUnavailable;
        }

        var version = package.PublishedVersion!.Value;
        var json = await db.Set<ConfigPackageVersion>().AsNoTracking()
            .Where(item => item.PackageId == package.Id && item.Version == version)
            .Select(item => item.Content)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var content = ConfigPackageEngine.TryParse(json);
        if (content is null || content.FormatVersion > ConfigPackageFormat.Current)
        {
            return ConfigPackageErrors.VersionIncompatible;
        }

        if (!ConfigPackageEngine.IsConsistent(services, content))
        {
            return ConfigPackageErrors.VersionIncompatible;
        }

        var (_, toApply) = await ConfigPackageEngine.DiffAsync(services, content, cancellationToken).ConfigureAwait(false);
        // 开通没有操作人：Guid.Empty 表示系统
        var applied = await ConfigPackageEngine.ApplyAsync(services, toApply, new ConfigApplyContext(Guid.Empty, timeProvider.GetUtcNow()), [], cancellationToken).ConfigureAwait(false);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        await RecordApplicationAsync(package.Id, version, tenantId, null, ConfigPackageApplication.ViaProvision, applied.Value, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    private async Task<Result<(Tenant Tenant, PackageContent Content)>> PrepareAsync(Guid id, int version, Guid? tenantId, CancellationToken cancellationToken)
    {
        if (tenantId is null)
        {
            return AppError.Validation(FieldError.Validation("tenantId", "validation.required"));
        }

        var json = await db.Set<ConfigPackageVersion>().AsNoTracking()
            .Where(item => item.PackageId == id && item.Version == version)
            .Select(item => item.Content)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return AppError.NotFound();
        }

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == tenantId.Value, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return AppError.NotFound();
        }

        if (tenant.ProvisionStatus != ProvisionStatuses.Succeeded)
        {
            return ConfigPackageErrors.TenantNotReady;
        }

        var content = ConfigPackageEngine.TryParse(json);
        if (content is null || content.FormatVersion > ConfigPackageFormat.Current)
        {
            return ConfigPackageErrors.VersionIncompatible;
        }

        return (tenant, content);
    }

    private async Task<Result<ConfigPackage>> SaveVersionAsync(
        Guid actorId, string code, string? name, string? description, string? note, PackageContent content, Guid? sourceTenantId, string? sourceTenantName, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var summary = new JsonObject();
        foreach (var (section, items) in content.Sections)
        {
            summary[section] = items.Count;
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var package = await db.Set<ConfigPackage>().SingleOrDefaultAsync(item => item.Code == code, cancellationToken).ConfigureAwait(false);
            if (package is null)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    return AppError.Validation(FieldError.Validation("name", "validation.required"));
                }

                package = new ConfigPackage
                {
                    Id = Guid.CreateVersion7(),
                    Code = code,
                    Name = name.Trim(),
                    Description = NullIfBlank(description),
                    LatestVersion = 0,
                    CreatedBy = actorId,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Add(package);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    package.Name = name.Trim();
                }

                if (description is not null)
                {
                    package.Description = NullIfBlank(description);
                }
            }

            package.LatestVersion++;
            package.UpdatedAt = now;
            db.Add(new ConfigPackageVersion
            {
                Id = Guid.CreateVersion7(),
                PackageId = package.Id,
                Version = package.LatestVersion,
                FormatVersion = content.FormatVersion,
                Content = content.ToJson(),
                Summary = summary.ToJsonString(),
                WarningCount = content.WarningCount,
                Note = NullIfBlank(note),
                SourceTenantId = sourceTenantId,
                SourceTenantName = sourceTenantName,
                CreatedBy = actorId,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return package;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation } postgres)
        {
            db.ChangeTracker.Clear();
            // 两人同时新建同一代码，或同时给同一个包导出新版本：后到者重试即可
            return postgres.ConstraintName == "ux_config_package_code" ? ConfigPackageErrors.CodeDuplicated : CommonErrors.ConcurrencyConflict;
        }
    }

    private async Task RecordApplicationAsync(Guid packageId, int version, Guid tenantId, Guid? actorId, string via, ConfigApplyDto applied, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        db.Add(new ConfigPackageApplication
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            PackageId = packageId,
            Version = version,
            AppliedBy = actorId,
            Via = via,
            Created = applied.Created,
            Updated = applied.Updated,
            AppliedAt = timeProvider.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static List<FieldError> ValidateIdentity(string? code, string? name, string? description, string? note)
    {
        var errors = new List<FieldError>();
        if (string.IsNullOrWhiteSpace(code))
        {
            errors.Add(FieldError.Validation("code", "validation.required"));
        }
        else if (!CodePattern().IsMatch(code.Trim()))
        {
            errors.Add(FieldError.Validation("code", "validation.pattern"));
        }

        if (name is { Length: > TenantManagementModel.MaxNameLength })
        {
            errors.Add(MaxLength("name", TenantManagementModel.MaxNameLength));
        }

        if (description is { Length: > TenantManagementModel.MaxDescriptionLength })
        {
            errors.Add(MaxLength("description", TenantManagementModel.MaxDescriptionLength));
        }

        if (note is { Length: > TenantManagementModel.MaxNoteLength })
        {
            errors.Add(MaxLength("note", TenantManagementModel.MaxNoteLength));
        }

        return errors;
    }

    private static FieldError MaxLength(string field, int max) =>
        FieldError.Validation(field, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = max });

    private static IReadOnlyList<ConfigSectionCountDto> SectionCounts(string summary)
    {
        try
        {
            return JsonNode.Parse(summary) is JsonObject obj
                ? [.. obj.Select(pair => new ConfigSectionCountDto(pair.Key, pair.Value?.GetValue<int>() ?? 0)).OrderBy(item => item.Code, StringComparer.Ordinal)]
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$")]
    private static partial Regex CodePattern();
}

/// <summary>
/// 配置包导入的内核扩展点实现（ADR 0075 #8）：开通租户时按包代码导入已发布的行业模板。
/// 调用方（开通步骤）已把租户上下文设为新租户，这里在同一作用域内驱动各内核分区。
/// </summary>
internal sealed class ConfigPackageApplier(ConfigPackageService packages, IServiceProvider services) : ITenantConfigPackageApplier
{
    public Task<bool> ExistsAsync(string packageCode, CancellationToken cancellationToken) => packages.TemplateExistsAsync(packageCode, cancellationToken);

    public Task<Result> ApplyAsync(Guid tenantId, string packageCode, CancellationToken cancellationToken) =>
        packages.ApplyTemplateAsync(services, tenantId, packageCode, cancellationToken);
}
