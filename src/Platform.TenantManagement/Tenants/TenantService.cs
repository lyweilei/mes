using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;

namespace Platform.TenantManagement.Tenants;

/// <summary>分页结果。</summary>
/// <typeparam name="T">行类型。</typeparam>
/// <param name="Items">当前页。</param>
/// <param name="Total">总数。</param>
/// <param name="Page">页码（从 1 开始）。</param>
/// <param name="PageSize">每页条数。</param>
public sealed record TenantPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize);

/// <summary>
/// 租户开通与查询（BE-402，PRD F-O01）。开通 = 建租户记录与步骤 → 逐步执行（各模块 <see cref="IAppModule.OnTenantProvisionedAsync"/>、配置包）→ 标记完成。
/// 每一步独立记录成败：失败停在该步，租户保持「开通失败」，重试只执行未成功的步骤；各步骤本身必须幂等，所以重试不会产生重复数据。
/// </summary>
[PlatformOperation]
internal sealed partial class TenantService(
    SystemDbContext db,
    AppModuleCatalog catalog,
    IServiceScopeFactory scopeFactory,
    IOperatorAuditLog audit,
    IOptions<TenantManagementOptions> options,
    TimeProvider timeProvider,
    ILogger<TenantService> logger)
{
    public const string TargetType = "tenant";
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxUserLimit = 100_000;
    private const string UniqueViolation = "23505";

    /// <summary>可开通的模块（来自已装配的业务模块），必选模块标出。</summary>
    public IReadOnlyList<AvailableModuleDto> AvailableModules()
    {
        var required = RequiredModules();
        return [.. catalog.Modules.Select(module => new AvailableModuleDto(module.Code, required.Contains(module.Code, StringComparer.Ordinal)))];
    }

    /// <summary>新建租户并开通。校验失败不留任何记录；记录建好后开通失败则租户保留（状态「开通失败」），可经 <see cref="ProvisionAsync"/> 重试。</summary>
    public async Task<Result<TenantDto>> CreateAsync(Guid actorId, CreateTenantRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validated = Validate(request);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        var tenant = validated.Value;
        // 手机号不再全平台唯一：同一手机号可以是不同租户的管理员，所以这里不检查手机号占用（新租户下尚无任何账号）
        if (await db.Set<Tenant>().AnyAsync(item => item.FactoryCode == tenant.FactoryCode, cancellationToken).ConfigureAwait(false))
        {
            return TenantErrors.FactoryCodeDuplicated;
        }

        if (tenant.CreditCode is { } creditCode
            && await db.Set<Tenant>().AnyAsync(item => item.CreditCode == creditCode, cancellationToken).ConfigureAwait(false))
        {
            return TenantErrors.CreditCodeDuplicated;
        }

        if (tenant.ConfigPackageCode is { } packageCode && !await PackageExistsAsync(packageCode, cancellationToken).ConfigureAwait(false))
        {
            return TenantErrors.ConfigPackageUnavailable;
        }

        var now = timeProvider.GetUtcNow();
        tenant.Id = Guid.CreateVersion7();
        tenant.CreatedBy = actorId;
        tenant.CreatedAt = now;
        tenant.UpdatedAt = now;
        db.Add(tenant);

        var sequence = 0;
        foreach (var module in tenant.Modules)
        {
            db.Add(NewStep(tenant.Id, TenantProvisionStep.ModulePrefix + module, ++sequence));
        }

        if (tenant.ConfigPackageCode is not null)
        {
            db.Add(NewStep(tenant.Id, TenantProvisionStep.ConfigPackageKey, ++sequence));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation } postgres)
        {
            // 并发创建同一信用代码：唯一索引兜底
            db.ChangeTracker.Clear();
            return postgres.ConstraintName == "ux_tenant_factory_code" ? TenantErrors.FactoryCodeDuplicated : TenantErrors.CreditCodeDuplicated;
        }

        await audit.WriteAsync(
            actorId,
            new OperatorAuditEntry(OperatorAuditActions.TenantCreate, TargetType, tenant.Id.ToString(), $"name={tenant.Name}; factory={tenant.FactoryCode}; kind={tenant.Kind}; users={tenant.UserLimit}; modules={string.Join(',', tenant.Modules)}"),
            cancellationToken).ConfigureAwait(false);

        return await RunProvisioningAsync(tenant.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 重试（或补跑）开通：只执行未成功的步骤，已完成的租户直接返回。正在开通中（心跳未超时）返回 <c>ops.tenant.provision_running</c>。租户不存在返回 404。
    /// </summary>
    public async Task<Result<TenantDto>> ProvisionAsync(Guid actorId, Guid tenantId, CancellationToken cancellationToken)
    {
        if (!await db.Set<Tenant>().AnyAsync(item => item.Id == tenantId, cancellationToken).ConfigureAwait(false))
        {
            return AppError.NotFound();
        }

        await audit.WriteAsync(actorId, new OperatorAuditEntry(OperatorAuditActions.TenantProvisionRetry, TargetType, tenantId.ToString()), cancellationToken).ConfigureAwait(false);
        return await RunProvisioningAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<TenantDto>> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == tenantId, cancellationToken).ConfigureAwait(false);
        if (tenant is null)
        {
            return AppError.NotFound();
        }

        var steps = await db.Set<TenantProvisionStep>().AsNoTracking()
            .Where(step => step.TenantId == tenantId)
            .OrderBy(step => step.Sequence)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return ToDto(tenant, steps);
    }

    public async Task<TenantPage<TenantListItemDto>> ListAsync(string? keyword, string? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var current = Math.Max(page ?? 1, 1);

        var query = db.Set<Tenant>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var pattern = $"%{EscapeLike(keyword.Trim())}%";
            query = query.Where(tenant => EF.Functions.ILike(tenant.Name, pattern, "\\") || EF.Functions.ILike(tenant.FactoryName, pattern, "\\") || EF.Functions.ILike(tenant.FactoryCode, pattern, "\\") || EF.Functions.ILike(tenant.AdminPhone, pattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var filter = status.Trim();
            query = query.Where(tenant => tenant.Status == filter);
        }

        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await query
            .OrderByDescending(tenant => tenant.CreatedAt).ThenByDescending(tenant => tenant.Id)
            .Skip((current - 1) * size).Take(size)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new TenantPage<TenantListItemDto>(
            [.. rows.Select(tenant => new TenantListItemDto(
                tenant.Id, tenant.Name, tenant.FactoryCode, tenant.FactoryName, tenant.AdminPhone, tenant.Kind, tenant.UserLimit, tenant.Modules, tenant.ValidUntil, tenant.Status, tenant.ProvisionStatus, tenant.CreatedAt,
                tenant.ValidUntil.AddDays(options.Value.GraceDays), tenant.DisabledReason))],
            total,
            current,
            size);
    }

    private async Task<Result<TenantDto>> RunProvisioningAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!await ClaimAsync(tenantId, cancellationToken).ConfigureAwait(false))
        {
            var current = await GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
            return current.IsSuccess && current.Value.ProvisionStatus == ProvisionStatuses.Running
                ? TenantErrors.ProvisionRunning
                : current;
        }

        // 认领之后不再随请求取消：中途取消会留下「开通中」的假象，直到心跳超时才能接管
        using var timeout = new CancellationTokenSource(options.Value.ProvisionTimeout);
        var token = timeout.Token;

        var tenant = await db.Set<Tenant>().AsNoTracking().SingleAsync(item => item.Id == tenantId, CancellationToken.None).ConfigureAwait(false);
        var steps = await db.Set<TenantProvisionStep>().Where(step => step.TenantId == tenantId).OrderBy(step => step.Sequence)
            .ToListAsync(CancellationToken.None).ConfigureAwait(false);

        foreach (var step in steps.Where(step => step.Status != StepStatuses.Succeeded))
        {
            await SetStepAsync(tenantId, step, StepStatuses.Running, error: null).ConfigureAwait(false);
            try
            {
                await ExecuteStepAsync(tenant, step.Key, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                LogStepFailed(logger, exception, tenantId, step.Key);
                var reason = Truncate($"{exception.GetType().Name}: {exception.Message}");
                await SetStepAsync(tenantId, step, StepStatuses.Failed, reason).ConfigureAwait(false);
                await FinishAsync(tenantId, ProvisionStatuses.Failed, reason).ConfigureAwait(false);
                return await GetAsync(tenantId, CancellationToken.None).ConfigureAwait(false);
            }

            await SetStepAsync(tenantId, step, StepStatuses.Succeeded, error: null).ConfigureAwait(false);
        }

        await FinishAsync(tenantId, ProvisionStatuses.Succeeded, error: null).ConfigureAwait(false);
        return await GetAsync(tenantId, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task ExecuteStepAsync(Tenant tenant, string key, CancellationToken cancellationToken)
    {
        if (key != TenantProvisionStep.ConfigPackageKey)
        {
            await InitializeModuleAsync(tenant, key[TenantProvisionStep.ModulePrefix.Length..], cancellationToken).ConfigureAwait(false);
            return;
        }

        // 每一步一个独立作用域：租户上下文只能设一次，且各模块的 DbContext 互不牵连
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant.Id, null);

        var applier = scope.ServiceProvider.GetService<ITenantConfigPackageApplier>()
            ?? throw new InvalidOperationException("配置包导入能力不可用");
        var applied = await applier.ApplyAsync(tenant.Id, tenant.ConfigPackageCode!, cancellationToken).ConfigureAwait(false);
        if (applied.IsFailure)
        {
            throw new InvalidOperationException($"导入配置包失败：{applied.Error.Code.Code}");
        }
    }

    /// <summary>在租户上下文里执行模块的开通钩子（幂等）。开通时按步骤调用；运营加购模块时对新增的模块再调用一次（BE-403）。</summary>
    internal async Task InitializeModuleAsync(Tenant tenant, string code, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenant.Id, null);
        var module = catalog.Modules.SingleOrDefault(item => string.Equals(item.Code, code, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"模块 {code} 不存在");
        await module.OnTenantProvisionedAsync(new TenantProvisionContext(tenant.Id, scope.ServiceProvider, tenant.AdminPhone), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>原子认领：只有「待开通 / 失败 / 心跳超时的开通中」可被认领，两个并发请求只有一个成功。</summary>
    private async Task<bool> ClaimAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        // 接管阈值不得短于一次开通的总时限：否则存活的请求可能被误接管
        var staleBefore = now - TimeSpan.FromTicks(Math.Max(options.Value.ProvisionStaleAfter.Ticks, (options.Value.ProvisionTimeout + TimeSpan.FromMinutes(1)).Ticks));
        var claimed = await db.Set<Tenant>()
            .Where(tenant => tenant.Id == tenantId
                && (tenant.ProvisionStatus == ProvisionStatuses.Pending
                    || tenant.ProvisionStatus == ProvisionStatuses.Failed
                    || (tenant.ProvisionStatus == ProvisionStatuses.Running && tenant.UpdatedAt < staleBefore)))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(tenant => tenant.ProvisionStatus, ProvisionStatuses.Running).SetProperty(tenant => tenant.UpdatedAt, now),
                cancellationToken).ConfigureAwait(false);
        return claimed > 0;
    }

    private async Task SetStepAsync(Guid tenantId, TenantProvisionStep step, string status, string? error)
    {
        var now = timeProvider.GetUtcNow();
        var finished = status is StepStatuses.Succeeded or StepStatuses.Failed ? now : (DateTimeOffset?)null;
        await db.Set<TenantProvisionStep>().Where(item => item.Id == step.Id)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(item => item.Status, status).SetProperty(item => item.Error, error).SetProperty(item => item.FinishedAt, finished),
                CancellationToken.None).ConfigureAwait(false);
        step.Status = status;

        // 心跳：每一步都推进 UpdatedAt，长时间没有进展才算中断
        await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.UpdatedAt, now), CancellationToken.None).ConfigureAwait(false);
    }

    private async Task FinishAsync(Guid tenantId, string status, string? error)
    {
        var now = timeProvider.GetUtcNow();
        var provisionedAt = status == ProvisionStatuses.Succeeded ? now : (DateTimeOffset?)null;
        await db.Set<Tenant>().Where(tenant => tenant.Id == tenantId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(tenant => tenant.ProvisionStatus, status)
                    .SetProperty(tenant => tenant.ProvisionError, error)
                    .SetProperty(tenant => tenant.ProvisionedAt, provisionedAt)
                    .SetProperty(tenant => tenant.UpdatedAt, now),
                CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<bool> PackageExistsAsync(string packageCode, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return scope.ServiceProvider.GetService<ITenantConfigPackageApplier>() is { } applier
            && await applier.ExistsAsync(packageCode, cancellationToken).ConfigureAwait(false);
    }

    private HashSet<string> RequiredModules() =>
        [.. options.Value.RequiredModules.Where(code => catalog.Modules.Any(module => string.Equals(module.Code, code, StringComparison.Ordinal)))];

    private Result<Tenant> Validate(CreateTenantRequest request)
    {
        var errors = new List<FieldError>();
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (name.Length > TenantManagementModel.MaxNameLength)
        {
            errors.Add(MaxLength("name", TenantManagementModel.MaxNameLength));
        }

        var factoryCode = request.FactoryCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(factoryCode))
        {
            errors.Add(FieldError.Validation("factoryCode", "validation.required"));
        }
        else if (!FactoryCodePattern().IsMatch(factoryCode))
        {
            errors.Add(FieldError.Validation("factoryCode", "validation.pattern"));
        }

        var factoryName = request.FactoryName?.Trim();
        if (string.IsNullOrEmpty(factoryName))
        {
            errors.Add(FieldError.Validation("factoryName", "validation.required"));
        }
        else if (factoryName.Length > TenantManagementModel.MaxNameLength)
        {
            errors.Add(MaxLength("factoryName", TenantManagementModel.MaxNameLength));
        }

        var licenseKey = NullIfBlank(request.BusinessLicenseKey);
        var licenseName = NullIfBlank(request.BusinessLicenseName);
        if (licenseKey is not null && (!BusinessLicenseStore.IsLicenseKey(licenseKey) || licenseName is null || licenseName.Length > 200))
        {
            errors.Add(FieldError.Validation("businessLicenseKey", "validation.option_invalid"));
        }

        var creditCode = NullIfBlank(request.CreditCode)?.ToUpperInvariant();
        if (creditCode is not null && !CreditCodePattern().IsMatch(creditCode))
        {
            errors.Add(FieldError.Validation("creditCode", "validation.pattern"));
        }

        var contactName = NullIfBlank(request.ContactName);
        if (contactName is { Length: > TenantManagementModel.MaxContactNameLength })
        {
            errors.Add(MaxLength("contactName", TenantManagementModel.MaxContactNameLength));
        }

        var contactPhone = NullIfBlank(request.ContactPhone);
        if (contactPhone is { Length: > TenantManagementModel.MaxContactPhoneLength })
        {
            errors.Add(MaxLength("contactPhone", TenantManagementModel.MaxContactPhoneLength));
        }

        var adminPhone = request.AdminPhone?.Trim();
        if (string.IsNullOrEmpty(adminPhone))
        {
            errors.Add(FieldError.Validation("adminPhone", "validation.required"));
        }
        else if (!MobilePattern().IsMatch(adminPhone))
        {
            errors.Add(FieldError.Validation("adminPhone", "validation.pattern"));
        }

        var kind = string.IsNullOrWhiteSpace(request.Kind) ? TenantKinds.Formal : request.Kind.Trim();
        if (!TenantKinds.All.Contains(kind, StringComparer.Ordinal))
        {
            errors.Add(FieldError.Validation("kind", "validation.option_invalid"));
        }

        if (request.UserLimit is null)
        {
            errors.Add(FieldError.Validation("userLimit", "validation.required"));
        }
        else if (request.UserLimit < 1)
        {
            errors.Add(FieldError.Validation("userLimit", "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 }));
        }
        else if (request.UserLimit > MaxUserLimit)
        {
            errors.Add(FieldError.Validation("userLimit", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxUserLimit }));
        }

        var modules = ResolveModules(request.Modules, errors);

        var validFrom = (request.ValidFrom ?? timeProvider.GetUtcNow()).ToUniversalTime();
        if (request.ValidUntil is null)
        {
            errors.Add(FieldError.Validation("validUntil", "validation.required"));
        }
        else if (request.ValidUntil.Value.ToUniversalTime() <= validFrom || request.ValidUntil.Value.ToUniversalTime() > TenantManagementModel.MaxValidUntil)
        {
            errors.Add(FieldError.Validation("validUntil", "validation.date"));
        }

        var packageCode = NullIfBlank(request.ConfigPackageCode);
        if (packageCode is { Length: > 64 })
        {
            errors.Add(MaxLength("configPackageCode", 64));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        // 校验通过后必填项都有值
        return new Tenant
        {
            Name = name!,
            FactoryCode = factoryCode!,
            FactoryName = factoryName!,
            BusinessLicenseKey = licenseKey,
            BusinessLicenseName = licenseKey is null ? null : licenseName,
            CreditCode = creditCode,
            ContactName = contactName,
            ContactPhone = contactPhone,
            AdminPhone = adminPhone!,
            Kind = kind,
            UserLimit = request.UserLimit!.Value,
            Modules = modules,
            ConfigPackageCode = packageCode,
            ValidFrom = validFrom,
            ValidUntil = request.ValidUntil!.Value.ToUniversalTime(),
        };
    }

    /// <summary>必选模块排在最前，其余按请求顺序去重；未知模块代码报校验错误。</summary>
    internal string[] ResolveModules(IReadOnlyList<string>? requested, List<FieldError> errors)
    {
        var known = catalog.Modules.Select(module => module.Code).ToHashSet(StringComparer.Ordinal);
        var result = new List<string>(RequiredModules().OrderBy(code => Array.IndexOf(options.Value.RequiredModules, code)));
        foreach (var code in (requested ?? []).Select(code => code?.Trim()).Where(code => !string.IsNullOrEmpty(code)))
        {
            if (!known.Contains(code!))
            {
                errors.Add(FieldError.Validation("modules", "validation.option_invalid"));
                break;
            }

            if (!result.Contains(code!, StringComparer.Ordinal))
            {
                result.Add(code!);
            }
        }

        return [.. result];
    }

    private static TenantProvisionStep NewStep(Guid tenantId, string key, int sequence) =>
        new() { Id = Guid.CreateVersion7(), TenantId = tenantId, Key = key, Sequence = sequence, Status = StepStatuses.Pending };

    private TenantDto ToDto(Tenant tenant, IReadOnlyList<TenantProvisionStep> steps) =>
        new(
            tenant.Id,
            tenant.Name,
            tenant.FactoryCode,
            tenant.FactoryName,
            tenant.BusinessLicenseName,
            tenant.CreditCode,
            tenant.ContactName,
            tenant.ContactPhone,
            tenant.AdminPhone,
            tenant.Kind,
            tenant.UserLimit,
            tenant.Modules,
            tenant.ConfigPackageCode,
            tenant.ValidFrom,
            tenant.ValidUntil,
            tenant.Status,
            tenant.ProvisionStatus,
            tenant.ProvisionError,
            tenant.ProvisionedAt,
            tenant.CreatedAt,
            [.. steps.Select(step => new TenantProvisionStepDto(step.Key, step.Status, step.Error, step.FinishedAt))],
            tenant.ValidUntil.AddDays(options.Value.GraceDays),
            tenant.DisabledAt,
            tenant.DisabledReason,
            tenant.Features);

    private static FieldError MaxLength(string field, int max) =>
        FieldError.Validation(field, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = max });

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value) => value.Length > 500 ? value[..500] : value;

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    [GeneratedRegex("^1[0-9]{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex MobilePattern();

    [GeneratedRegex("^[0-9A-Z_-]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex FactoryCodePattern();

    [GeneratedRegex("^[0-9A-Z]{18}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreditCodePattern();

    [LoggerMessage(Level = LogLevel.Error, Message = "租户 {TenantId} 开通步骤 {Step} 失败")]
    private static partial void LogStepFailed(ILogger logger, Exception exception, Guid tenantId, string step);
}
