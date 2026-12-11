using BaseData.Contracts.MaterialCategories;
using BaseData.Domain;
using BaseData.Domain.MaterialCategories;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;

namespace BaseData.Application.MaterialCategories;

/// <summary>
/// 物料分类用例（F-B02，BE-114）。一个命令一个事务。规则：编码租户内唯一且创建后不可改，按编码规则
/// （<see cref="MaterialCategoryObject.Code"/>）自动生成或手工输入；上级不能是自己或自己的下级；有子分类或物料的分类不可删除。
/// </summary>
public sealed class MaterialCategoryService(
    IMaterialCategoryRepository repository,
    IMaterialCategoryUsage usage,
    INumberingService numbering,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<Result<MaterialCategoryListResponse>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var categories = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new MaterialCategoryListResponse { Items = [.. categories.Select(ToDto)] };
    }

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(token => repository.LookupAsync(keyword, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse { Items = [.. items.Select(category => new LookupItem { Id = category.Id, Label = category.Name })], Total = total, Page = currentPage, PageSize = size };
    }

    public async Task<Result<MaterialCategoryDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var category = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return category is null ? AppError.NotFound() : ToDto(category);
    }

    public async Task<Result<MaterialCategoryDto>> CreateAsync(SaveMaterialCategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        // 手工模式下编码缺失由 Create 报字段错误；自动模式先校验其余输入再取号，输入有误不白占号
        var mode = await numbering.GetModeAsync(MaterialCategoryObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        var code = request.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            if (MaterialCategory.ValidateInput(request.Name, request.CodeSegment) is { Count: > 0 } invalid)
            {
                return AppError.Validation([.. invalid]);
            }

            var resolved = await numbering.ResolveCodeAsync(MaterialCategoryObject.Code, request.Code, null, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<MaterialCategoryDto>>(
                async token =>
                {
                    var created = MaterialCategory.Create(code, request.Name, request.ParentId, request.CodeSegment, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }

                    var category = created.Value;
                    if (await repository.CodeExistsAsync(category.Code, token).ConfigureAwait(false))
                    {
                        return CodeDuplicated(category.Code);
                    }

                    if (request.ParentId is { } parent && await repository.FindAsync(parent, token).ConfigureAwait(false) is null)
                    {
                        return ParentInvalid();
                    }

                    repository.Add(category);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(category);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (MaterialCategoryCodeDuplicatedException)
        {
            // 并发新增同一编码（手工输入）：唯一索引兜底
            return CodeDuplicated(code!.Trim()); // 走到唯一索引说明编码已通过非空校验
        }
        catch (MaterialCategoryRelationViolatedException)
        {
            // 校验之后上级被并发删除
            return ParentInvalid();
        }
    }

    /// <summary>修改：编码不可改（提交的值与库中相同放行）。</summary>
    public async Task<Result<MaterialCategoryDto>> UpdateAsync(Guid id, SaveMaterialCategoryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<MaterialCategoryDto>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } category)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (request.Code is not null && !string.Equals(request.Code.Trim(), category.Code, StringComparison.Ordinal))
                    {
                        return new AppError(PermErrors.FieldReadonly, new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = MaterialCategoryFields.Code });
                    }

                    if (request.ParentId != category.ParentCategoryId)
                    {
                        // 先锁树再读：另一个并发修改提交后，这里读到的就是它的结果
                        await repository.LockTreeAsync(token).ConfigureAwait(false);
                        var parentOf = await repository.GetParentMapAsync(token).ConfigureAwait(false);
                        if (TreeRules.WouldCreateCycle(id, request.ParentId, parentOf))
                        {
                            return MaterialCategoryErrors.CircularParent;
                        }

                        if (request.ParentId is { } parent && await repository.FindAsync(parent, token).ConfigureAwait(false) is null)
                        {
                            return ParentInvalid();
                        }
                    }

                    var updated = category.Update(request.Name, request.ParentId, request.CodeSegment, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(category, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(category);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (MaterialCategoryRelationViolatedException)
        {
            return ParentInvalid();
        }
    }

    /// <summary>删除：有子分类或物料时不可删除（F-B02）。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } category)
                    {
                        return AppError.NotFound();
                    }

                    if (await repository.HasChildrenAsync(id, token).ConfigureAwait(false))
                    {
                        return MaterialCategoryErrors.HasChildren;
                    }

                    if (await usage.HasMaterialsAsync(id, token).ConfigureAwait(false))
                    {
                        return CommonErrors.RecordReferenced;
                    }

                    repository.Remove(category);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            // 同时被他人删除
            return AppError.NotFound();
        }
        catch (MaterialCategoryRelationViolatedException)
        {
            // 校验之后又有人在它下面新增了分类
            return MaterialCategoryErrors.HasChildren;
        }
    }

    private static MaterialCategoryDto ToDto(MaterialCategory category) => new()
    {
        Id = category.Id,
        Code = category.Code,
        Name = category.Name,
        ParentId = category.ParentCategoryId,
        CodeSegment = category.CodeSegment,
        Version = category.Version,
        CreatedAt = category.CreatedAt,
        UpdatedAt = category.UpdatedAt,
    };

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError ParentInvalid() =>
        AppError.Validation(FieldError.Validation(MaterialCategoryFields.ParentId, "validation.reference_invalid"));

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);
}
