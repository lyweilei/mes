using BaseData.Contracts.Departments;
using BaseData.Domain.Departments;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.Application.Departments;

/// <summary>
/// 部门用例（F-B07，BE-101）。一个命令一个事务。规则：编码租户内唯一且创建后不可改；上级不能是自己或自己的下级；
/// 选择的上级、负责人必须存在，且新选的不能是已停用的；有下级或有用户属于该部门时不可删除（只能停用）。
/// </summary>
public sealed class DepartmentService(
    IDepartmentRepository repository,
    IDepartmentUserDirectory users,
    IDataScopeProvider scopes,
    IOrganizationDirectory organization,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<Result<DepartmentListResponse>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var visible = await GetVisibilityAsync(cancellationToken).ConfigureAwait(false);
        var departments = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new DepartmentListResponse { Items = [.. departments.Where(department => visible(department.Id)).Select(ToDto)] };
    }

    /// <summary>
    /// 当前用户所属的启用部门。只按令牌中的用户取自己的归属，不受部门数据范围影响（这是用户自己的信息，
    /// 不要求部门查看权限）；已停用的部门不返回。
    /// </summary>
    public async Task<Result<MyDepartmentListResponse>> ListMineAsync(CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var mine = await organization.GetUserDepartmentIdsAsync(tenantContext.UserId!.Value, cancellationToken).ConfigureAwait(false); // RequireUser 已确认
        var departments = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new MyDepartmentListResponse
        {
            Items = [.. departments.Where(department => department.IsEnabled && mine.Contains(department.Id))
                .Select(department => new MyDepartmentDto { Id = department.Id, Code = department.Code, Name = department.Name })],
        };
    }

    public async Task<Result<DepartmentDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var visible = await GetVisibilityAsync(cancellationToken).ConfigureAwait(false);
        var department = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return department is null || !visible(department.Id) ? AppError.NotFound() : ToDto(department); // 范围之外与不存在不作区分
    }

    public async Task<Result<DepartmentDto>> CreateAsync(SaveDepartmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<DepartmentDto>>(
                async token =>
                {
                    var created = Department.Create(
                        request.Code, request.Name, request.ParentId, request.LeaderUserId, request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }

                    var department = created.Value;
                    if (await repository.CodeExistsAsync(department.Code, token).ConfigureAwait(false))
                    {
                        return CodeDuplicated(department.Code);
                    }

                    if (await CheckReferencesAsync(department.ParentDepartmentId, department.LeaderUserId, current: null, token).ConfigureAwait(false) is { } invalid)
                    {
                        return invalid;
                    }

                    repository.Add(department);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(department);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DepartmentCodeDuplicatedException)
        {
            // 并发新增同一编码：唯一索引兜底
            return CodeDuplicated(request.Code!.Trim()); // 走到唯一索引说明编码已通过非空校验
        }
        catch (DepartmentRelationViolatedException)
        {
            // 校验之后上级被并发删除
            return ParentInvalid();
        }
    }

    /// <summary>修改：编码不可改（提交的值与库中相同放行）；未改动的上级、负责人即使已停用也放行。</summary>
    public async Task<Result<DepartmentDto>> UpdateAsync(Guid id, SaveDepartmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var visible = await GetVisibilityAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<DepartmentDto>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } department || !visible(department.Id))
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (request.Code is not null && !string.Equals(request.Code.Trim(), department.Code, StringComparison.Ordinal))
                    {
                        return new AppError(PermErrors.FieldReadonly, new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = DepartmentFields.Code });
                    }

                    if (request.ParentId != department.ParentDepartmentId)
                    {
                        // 先锁树再读：另一个并发修改提交后，这里读到的就是它的结果
                        await repository.LockTreeAsync(token).ConfigureAwait(false);
                        var parentOf = await repository.GetParentMapAsync(token).ConfigureAwait(false);
                        if (DepartmentTree.WouldCreateCycle(id, request.ParentId, parentOf))
                        {
                            return DepartmentErrors.CircularParent;
                        }
                    }

                    if (await CheckReferencesAsync(request.ParentId, request.LeaderUserId, department, token).ConfigureAwait(false) is { } invalid)
                    {
                        return invalid;
                    }

                    var updated = department.Update(
                        request.Name, request.ParentId, request.LeaderUserId, request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(department, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToDto(department);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (DepartmentRelationViolatedException)
        {
            return ParentInvalid();
        }
    }

    /// <summary>删除：有下级或有用户属于该部门时不可删除，只能停用（F-B07）。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var visible = await GetVisibilityAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } department || !visible(department.Id))
                    {
                        return AppError.NotFound();
                    }

                    if (await repository.HasChildrenAsync(id, token).ConfigureAwait(false))
                    {
                        return DepartmentErrors.HasChildren;
                    }

                    if (await users.HasUsersAsync(id, token).ConfigureAwait(false))
                    {
                        return CommonErrors.RecordReferenced;
                    }

                    repository.Remove(department);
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
        catch (DepartmentRelationViolatedException)
        {
            // 校验之后又有人在它下面新增了部门
            return DepartmentErrors.HasChildren;
        }
    }

    /// <summary>上级与负责人必须存在（400 字段错误）；改动过的（新增，或与当前值不同的）不能是已停用的（422 <c>common.record.disabled</c>，参数 <c>name</c>）。</summary>
    private async Task<AppError?> CheckReferencesAsync(Guid? parentId, Guid? leaderUserId, Department? current, CancellationToken cancellationToken)
    {
        var errors = new List<FieldError>();

        if (parentId is { } parent)
        {
            if (parent == current?.Id)
            {
                // 自己作自己的上级：已由循环判定拒绝，这里不重复
            }
            else if (await repository.FindAsync(parent, cancellationToken).ConfigureAwait(false) is not { } parentDepartment)
            {
                errors.Add(FieldError.Validation(DepartmentFields.ParentId, "validation.reference_invalid"));
            }
            else if (!parentDepartment.IsEnabled && parent != current?.ParentDepartmentId)
            {
                return new AppError(CommonErrors.RecordDisabled, Name(parentDepartment.Name));
            }
        }

        if (leaderUserId is { } leader)
        {
            if (await users.FindUserAsync(leader, cancellationToken).ConfigureAwait(false) is not { } user)
            {
                errors.Add(FieldError.Validation(DepartmentFields.LeaderUserId, "validation.reference_invalid"));
            }
            else if (!user.IsEnabled && leader != current?.LeaderUserId)
            {
                return new AppError(CommonErrors.RecordDisabled, Name(user.Name));
            }
        }

        return errors.Count > 0 ? AppError.Validation(errors) : null;
    }

    private static DepartmentDto ToDto(Department department) => new()
    {
        Id = department.Id,
        Code = department.Code,
        Name = department.Name,
        ParentId = department.ParentDepartmentId,
        LeaderUserId = department.LeaderUserId,
        IsEnabled = department.IsEnabled,
        Version = department.Version,
        CreatedAt = department.CreatedAt,
        UpdatedAt = department.UpdatedAt,
    };

    private static Dictionary<string, object?> Name(string name) => new(StringComparer.Ordinal) { ["name"] = name };

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError ParentInvalid() =>
        AppError.Validation(FieldError.Validation(DepartmentFields.ParentId, "validation.reference_invalid"));

    /// <summary>当前用户可见部门的判定：数据范围内的部门；范围含「本人」时再加上自己所属的部门。</summary>
    private async Task<Func<Guid, bool>> GetVisibilityAsync(CancellationToken cancellationToken)
    {
        var scope = await scopes.GetAsync(BaseDataDataScopes.Department, cancellationToken).ConfigureAwait(false);
        if (scope.All)
        {
            return _ => true;
        }

        var mine = scope.Self && tenantContext.UserId is { } me
            ? await organization.GetUserDepartmentIdsAsync(me, cancellationToken).ConfigureAwait(false)
            : new HashSet<Guid>();
        return id => DataScopeRules.CanSeeDepartment(scope, id, mine);
    }

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);
}
