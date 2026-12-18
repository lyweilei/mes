using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 租户的模块开通与功能开关（BE-403，PRD F-O02）。两者都是租户记录上的集合，整体替换、即时生效：
/// 接口拒绝与菜单过滤在每个请求里重新读取租户记录，所以加购后无需重新登录。
/// </summary>
[PlatformOperation]
internal sealed partial class TenantSubscriptionService(SystemDbContext db, TenantService tenants, IOperatorAuditLog audit, TimeProvider timeProvider)
{
    public const int MaxFeatureKeyLength = 64;
    public const int MaxFeatures = 100;

    /// <summary>
    /// 设置开通的模块：必选模块自动保留，未知模块代码按 <c>modules</c> 字段报错。新增的模块先在租户上下文里执行开通钩子（预置数据，幂等），
    /// 成功后才写入租户记录，钩子失败则模块列表不变、可重试；去掉的模块数据保留。开通尚未完成的租户返回 <c>ops.tenant.not_ready</c>。
    /// </summary>
    public async Task<Result<TenantDto>> UpdateModulesAsync(Guid actorId, Guid tenantId, UpdateTenantModulesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Modules is null)
        {
            return AppError.Validation(FieldError.Validation("modules", "validation.required"));
        }

        var errors = new List<FieldError>();
        var modules = tenants.ResolveModules(request.Modules, errors);
        if (errors.Count > 0)
        {
            return AppError.Validation([.. errors]);
        }

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == tenantId, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return AppError.NotFound();
        }

        if (tenant.ProvisionStatus != ProvisionStatuses.Succeeded)
        {
            return TenantErrors.NotReady;
        }

        var added = modules.Except(tenant.Modules, StringComparer.Ordinal).ToList();
        foreach (var code in added)
        {
            await tenants.InitializeModuleAsync(tenant, code, cancellationToken).ConfigureAwait(false);
        }

        var now = timeProvider.GetUtcNow();
        await db.Set<Tenant>().Where(item => item.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Modules, modules).SetProperty(item => item.UpdatedAt, now), cancellationToken)
            .ConfigureAwait(false);

        var removed = tenant.Modules.Except(modules, StringComparer.Ordinal).ToList();
        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(
                OperatorAuditActions.TenantModulesUpdate,
                TenantService.TargetType,
                tenantId.ToString(),
                $"added={string.Join(',', added)}; removed={string.Join(',', removed)}"),
            cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 对已开通的租户重新执行其各模块的开通钩子（钩子幂等），补齐新版本新增的预置数据（预置角色、打印模板、常用计量单位等）；已有数据不覆盖。
    /// 开通尚未完成的租户返回 <c>ops.tenant.not_ready</c>。
    /// </summary>
    public async Task<Result<TenantDto>> SyncInitDataAsync(Guid actorId, Guid tenantId, CancellationToken cancellationToken)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == tenantId, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return AppError.NotFound();
        }

        if (tenant.ProvisionStatus != ProvisionStatuses.Succeeded)
        {
            return TenantErrors.NotReady;
        }

        await RunModuleHooksAsync(tenant, cancellationToken).ConfigureAwait(false);
        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.TenantInitDataSync, TenantService.TargetType, tenantId.ToString(), $"modules={string.Join(',', tenant.Modules)}"),
            cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>对所有已开通的租户执行 <see cref="SyncInitDataAsync"/>：单个租户失败不影响其他租户，失败原因在结果里逐个列出。发版后执行一次即可。</summary>
    public async Task<SyncInitDataResult> SyncAllInitDataAsync(Guid actorId, CancellationToken cancellationToken)
    {
        var all = await db.Set<Tenant>().AsNoTracking().Where(item => item.ProvisionStatus == ProvisionStatuses.Succeeded)
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var failures = new List<SyncInitDataFailure>();
        foreach (var tenant in all)
        {
            try
            {
                await RunModuleHooksAsync(tenant, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                failures.Add(new SyncInitDataFailure(tenant.Id, $"{exception.GetType().Name}: {exception.Message}"));
            }
        }

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.TenantInitDataSync, TenantService.TargetType, "*", $"total={all.Count}; failed={failures.Count}"),
            cancellationToken).ConfigureAwait(false);
        return new SyncInitDataResult(all.Count, all.Count - failures.Count, failures);
    }

    private async Task RunModuleHooksAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        var known = tenants.AvailableModules().Select(module => module.Code).ToHashSet(StringComparer.Ordinal);
        foreach (var code in tenant.Modules.Where(known.Contains))
        {
            await tenants.InitializeModuleAsync(tenant, code, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>设置功能开关：整体替换，去重并排序；键不合法按 <c>features</c> 字段报错。</summary>
    public async Task<Result<TenantDto>> UpdateFeaturesAsync(Guid actorId, Guid tenantId, UpdateTenantFeaturesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Features is null)
        {
            return AppError.Validation(FieldError.Validation("features", "validation.required"));
        }

        var features = request.Features.Select(key => key?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (features.Length > MaxFeatures || features.Any(key => key.Length is 0 or > MaxFeatureKeyLength || !FeatureKeyPattern().IsMatch(key)))
        {
            return AppError.Validation(FieldError.Validation("features", "validation.option_invalid"));
        }

        var previous = await db.Set<Tenant>().AsNoTracking().Where(item => item.Id == tenantId).Select(item => item.Features).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (previous is null)
        {
            return AppError.NotFound();
        }

        var now = timeProvider.GetUtcNow();
        await db.Set<Tenant>().Where(item => item.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Features, features).SetProperty(item => item.UpdatedAt, now), cancellationToken)
            .ConfigureAwait(false);

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(
                OperatorAuditActions.TenantFeaturesUpdate,
                TenantService.TargetType,
                tenantId.ToString(),
                $"enabled={string.Join(',', features.Except(previous, StringComparer.Ordinal))}; disabled={string.Join(',', previous.Except(features, StringComparer.Ordinal))}"),
            cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>调整购买的启用用户数：即时生效（额度每次现读），不影响现有用户；超出范围按 <c>userLimit</c> 字段报错。</summary>
    public async Task<Result<TenantDto>> UpdateUserLimitAsync(Guid actorId, Guid tenantId, UpdateTenantUserLimitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.UserLimit is not { } limit)
        {
            return AppError.Validation(FieldError.Validation("userLimit", "validation.required"));
        }

        if (limit < 1)
        {
            return AppError.Validation(FieldError.Validation("userLimit", "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 }));
        }

        if (limit > TenantService.MaxUserLimit)
        {
            return AppError.Validation(FieldError.Validation("userLimit", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = TenantService.MaxUserLimit }));
        }

        var previous = await db.Set<Tenant>().AsNoTracking().Where(item => item.Id == tenantId).Select(item => (int?)item.UserLimit).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (previous is null)
        {
            return AppError.NotFound();
        }

        var now = timeProvider.GetUtcNow();
        await db.Set<Tenant>().Where(item => item.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UserLimit, limit).SetProperty(item => item.UpdatedAt, now), cancellationToken)
            .ConfigureAwait(false);

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.TenantUserLimitUpdate, TenantService.TargetType, tenantId.ToString(), $"from={previous}; to={limit}"),
            cancellationToken).ConfigureAwait(false);
        return await tenants.GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    [GeneratedRegex("^[a-z][a-z0-9_.]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureKeyPattern();
}
