using BaseData.Contracts.Units;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Quantities;

namespace BaseData.Application.Units;

/// <summary>
/// 计量单位用例（F-B01，BE-113）。一个命令一个事务。规则：编码租户内唯一且创建后不可改；精度位数 0–6，取舍规则三选一；
/// 被物料使用的单位不可删除（只能停用）；精度与取舍规则修改只影响之后的录入与计算。
/// </summary>
public sealed class UnitService(
    IUnitRepository repository,
    IUnitUsage usage,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    /// <summary>开通租户时预置的常用单位：编码、名称、精度位数、取舍规则（PRD F-B01）。</summary>
    public static IReadOnlyList<(string Code, string Name, int Scale, RoundingRule Rounding)> DefaultUnits { get; } =
    [
        ("PCS", "个", 0, RoundingRule.HalfUp),
        ("ITEM", "件", 0, RoundingRule.HalfUp),
        ("SET", "套", 0, RoundingRule.HalfUp),
        ("BOX", "箱", 0, RoundingRule.HalfUp),
        ("KG", "千克", 3, RoundingRule.HalfUp),
        ("G", "克", 2, RoundingRule.HalfUp),
        ("T", "吨", 3, RoundingRule.HalfUp),
        ("M", "米", 3, RoundingRule.HalfUp),
        ("MM", "毫米", 2, RoundingRule.HalfUp),
        ("L", "升", 3, RoundingRule.HalfUp),
    ];

    public async Task<Result<UnitListResponse>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var units = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new UnitListResponse { Items = [.. units.Select(ToDto)] };
    }

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的单位。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(token => repository.LookupAsync(keyword, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse { Items = [.. items.Select(unit => new LookupItem { Id = unit.Id, Label = unit.Name })], Total = total, Page = currentPage, PageSize = size };
    }

    public async Task<Result<UnitDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var unit = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return unit is null ? AppError.NotFound() : ToDto(unit);
    }

    public async Task<Result<UnitDto>> CreateAsync(SaveUnitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<UnitDto>>(
                async token =>
                {
                    var created = Unit.Create(request.Code, request.Name, request.Scale, request.Rounding, request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId);
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }

                    var unit = created.Value;
                    if (await repository.CodeExistsAsync(unit.Code, token).ConfigureAwait(false))
                    {
                        return CodeDuplicated(unit.Code);
                    }

                    repository.Add(unit);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(unit);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (UnitCodeDuplicatedException)
        {
            return CodeDuplicated(request.Code!.Trim()); // 走到唯一索引说明编码已通过非空校验
        }
    }

    /// <summary>修改：编码不可改（提交的值与库中相同放行）。</summary>
    public async Task<Result<UnitDto>> UpdateAsync(Guid id, SaveUnitRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<UnitDto>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } unit)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (request.Code is not null && !string.Equals(request.Code.Trim(), unit.Code, StringComparison.Ordinal))
                    {
                        return new AppError(PermErrors.FieldReadonly, new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = UnitFields.Code });
                    }

                    var updated = unit.Update(request.Name, request.Scale, request.Rounding, request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId);
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(unit, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(unit);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>删除：被物料使用的单位不可删除，只能停用（F-B01）。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } unit)
                    {
                        return AppError.NotFound();
                    }

                    if (await usage.IsUsedAsync(id, token).ConfigureAwait(false))
                    {
                        return CommonErrors.RecordReferenced;
                    }

                    repository.Remove(unit);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return AppError.NotFound(); // 同时被他人删除
        }
    }

    /// <summary>
    /// 开通租户时预置常用单位（<see cref="DefaultUnits"/>）。幂等：已存在的编码跳过（租户改过的不覆盖）；并发开通由唯一索引兜底，已被他人建好视为成功。
    /// </summary>
    public async Task EnsureDefaultUnitsAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            throw new InvalidOperationException("预置计量单位前必须确定租户上下文。");
        }

        try
        {
            await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    var now = timeProvider.GetUtcNow();
                    foreach (var (code, name, scale, rounding) in DefaultUnits)
                    {
                        if (await repository.CodeExistsAsync(code, token).ConfigureAwait(false))
                        {
                            continue;
                        }

                        var created = Unit.Create(code, name, scale, QuantityRounding.ToWire(rounding), true, now, null);
                        repository.Add(created.Value); // 预置数据必然合法
                    }

                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (UnitCodeDuplicatedException)
        {
            // 并发开通：另一个事务已建好，整体回滚，由它的结果为准；再来一遍补齐缺的
            await EnsureDefaultUnitsAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static UnitDto ToDto(Unit unit) => new()
    {
        Id = unit.Id,
        Code = unit.Code,
        Name = unit.Name,
        Scale = unit.Scale,
        Rounding = QuantityRounding.ToWire(unit.Rounding),
        IsEnabled = unit.IsEnabled,
        Version = unit.Version,
        CreatedAt = unit.CreatedAt,
        UpdatedAt = unit.UpdatedAt,
    };

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);
}
