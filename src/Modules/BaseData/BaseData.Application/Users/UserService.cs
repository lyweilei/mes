using System.Text.Json;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Accounts;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.Application.Users;

/// <summary>
/// 用户用例（F-B09，BE-102）。一个命令一个事务；平台层登录账号（手机号 → 租户 + 用户）经 <see cref="ITenantUserAccountRegistry"/> 同步，
/// 它在另一个库上下文里，不在本事务内：先保存用户、再同步账号，账号同步失败就让用户事务回滚；提交之后才失败则补偿账号。
/// 规则：账号租户内唯一且不可改；手机号全平台唯一且不可改；所属部门必须存在，新选的不能是已停用的；
/// 停用用户 = 停用其登录账号（不能登录、不能续期，立即失效整体由 BE-105 完成）。
/// </summary>
public sealed class UserService(
    IUserRepository repository,
    ITenantUserAccountRegistry accounts,
    IAccountPhoneChanger phoneChanger,
    ITenantEntitlements entitlements,
    IDataScopeProvider scopes,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<Result<UserListResponse>> ListAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (query.Page < 1 || query.PageSize < 1 || query.PageSize > UserListQuery.MaxPageSize)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: $"page ≥ 1，pageSize 在 1–{UserListQuery.MaxPageSize} 之间");
        }

        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        var (items, total) = await repository.ExecuteInTransactionAsync(
            token => repository.QueryAsync(query, scope, tenantContext.UserId, token), cancellationToken).ConfigureAwait(false);
        return new UserListResponse { Items = [.. items.Select(ToDto)], Total = total, Page = query.Page, PageSize = query.PageSize };
    }

    /// <summary>
    /// 用户候选（只要登录，ADR 0066）：只含启用的用户，标签为姓名，<c>attrs.account</c> 带出账号以区分重名；不受用户数据范围限制，
    /// 也不返回手机号、部门等其他字段。供审批转交等「选一个同事」场景，这类场景的操作人通常没有查看用户的权限。
    /// </summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(
            token => repository.LookupAsync(keyword, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse
        {
            Items = [.. items.Select(user => new LookupItem
            {
                Id = user.Id,
                Label = user.Name,
                Attrs = new Dictionary<string, JsonElement> { ["account"] = JsonSerializer.SerializeToElement(user.Account) },
            })],
            Total = total,
            Page = currentPage,
            PageSize = size,
        };
    }

    /// <summary>
    /// 按 ID 批量解析姓名（只要登录，ADR 0067）：历史审批 / 日志里的人可能已停用，所以不限启用状态；不受数据范围限制，
    /// 只返回 ID 与姓名。不存在或不属于本租户的 ID 不出现在结果里（不区分，避免探测）。
    /// </summary>
    public async Task<Result<UserNamesResponse>> GetNamesAsync(IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var distinct = ids is null ? [] : ids.Distinct().ToList();
        if (distinct.Count > UserNamesResponse.MaxIds)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: $"ids 一次最多 {UserNamesResponse.MaxIds} 个");
        }

        if (distinct.Count == 0)
        {
            return new UserNamesResponse { Items = [] };
        }

        var found = await repository.ExecuteInTransactionAsync(
            token => repository.FindNamesAsync(distinct, token), cancellationToken).ConfigureAwait(false);
        return new UserNamesResponse { Items = [.. found.Select(user => new UserNameDto { Id = user.Id, Name = user.Name })] };
    }

    public async Task<Result<UserDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        var user = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return user is null || !CanSee(scope, user) ? AppError.NotFound() : ToDto(user); // 范围之外与不存在不作区分
    }

    public async Task<Result<UserDto>> CreateAsync(SaveUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        // 租户管理员只能由开通租户生成（ProvisionTenantAdminAsync），普通新增永远是普通用户
        return await CreateCoreAsync(
            () => AppUser.Create(request.Account, request.Name, request.Phone, request.DepartmentIds ?? [], request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId!.Value), // RequireUser 已确认
            enforceQuota: true,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 开通租户时创建租户管理员（PRD F-A07；<c>OnTenantProvisionedAsync</c> 调用）。调用方须已把租户上下文设为新租户（没有用户）。
    /// <b>幂等</b>：本租户已有管理员则直接返回其用户 ID（BE-402 要求开通失败可重试不重复）。
    /// </summary>
    public async Task<Result<Guid>> ProvisionTenantAdminAsync(string adminPhone, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (await repository.ExecuteInTransactionAsync(repository.FindTenantAdminIdAsync, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        var created = await CreateCoreAsync(() => AppUser.CreateTenantAdmin(adminPhone, timeProvider.GetUtcNow()), enforceQuota: false, cancellationToken).ConfigureAwait(false);
        return created.IsSuccess ? created.Value.Id : created.Error;
    }

    private bool CanSee(DataScope scope, AppUser user) =>
        DataScopeRules.CanSeeUser(scope, tenantContext.UserId, user.Id, user.DepartmentIds);

    private async Task<Result<UserDto>> CreateCoreAsync(Func<Result<AppUser>> build, bool enforceQuota, CancellationToken cancellationToken)
    {
        var registered = (Guid?)null;
        var account = "";
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<UserDto>>(
                async token =>
                {
                    var created = build();
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }

                    var user = created.Value;
                    account = user.Account;
                    if (await repository.AccountExistsAsync(user.Account, token).ConfigureAwait(false))
                    {
                        return CodeDuplicated(user.Account);
                    }

                    if (await CheckDepartmentsAsync(user.DepartmentIds, current: [], token).ConfigureAwait(false) is { } invalid)
                    {
                        return invalid;
                    }

                    // 租户管理员是开通时自带的，不受购买数限制；其余启用的新用户占一个名额
                    if (enforceQuota && user.IsEnabled && await CheckQuotaAsync(token).ConfigureAwait(false) is { } full)
                    {
                        return full;
                    }

                    repository.Add(user);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);

                    // 手机号全平台唯一由平台层判定；失败则回滚本事务（异常离开事务即回滚）
                    var registration = await accounts.RegisterAsync(tenantContext.TenantId!.Value, user.Id, user.Phone, token).ConfigureAwait(false); // 调用方已确认租户
                    if (registration.IsFailure)
                    {
                        throw new AccountSyncFailedException(registration.Error);
                    }

                    registered = user.Id;
                    if (!user.IsEnabled)
                    {
                        await SyncEnabledAsync(user.Id, enabled: false, token).ConfigureAwait(false);
                    }

                    return ToDto(user);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (AccountSyncFailedException failure)
        {
            if (registered is { } userId)
            {
                // 登记成功、随后的状态同步失败：事务已回滚，撤销已登记的账号
                await accounts.UnregisterAsync(userId, CancellationToken.None).ConfigureAwait(false);
            }

            return failure.Error;
        }
        catch (UserAccountDuplicatedException)
        {
            return CodeDuplicated(account);
        }
        catch (TenantAdminDuplicatedException)
        {
            return CommonErrors.RequestDuplicated; // 并发开通：另一个请求已创建管理员
        }
        catch (UserRelationViolatedException)
        {
            return DepartmentInvalid();
        }
        catch when (registered is not null)
        {
            // 提交（或其后）失败：撤销刚登记的账号，免得手机号被一个不存在的用户占着
            await accounts.UnregisterAsync(registered!.Value, CancellationToken.None).ConfigureAwait(false); // when 条件已确认
            throw;
        }
    }

    /// <summary>修改：账号、手机号不可改（提交的值与库中相同放行）；所属部门整体替换；状态变化同步登录账号。</summary>
    public async Task<Result<UserDto>> UpdateAsync(Guid id, SaveUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        (Guid UserId, bool Previous)? synced = null;
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<UserDto>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } user || !CanSee(scope, user))
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (request.Account is not null && !string.Equals(request.Account.Trim(), user.Account, StringComparison.Ordinal))
                    {
                        return ReadOnly(UserFields.Account);
                    }

                    if (request.Phone is not null && !string.Equals(request.Phone.Trim(), user.Phone, StringComparison.Ordinal))
                    {
                        return ReadOnly(UserFields.Phone);
                    }

                    var departmentIds = request.DepartmentIds ?? [];
                    if (await CheckDepartmentsAsync([.. departmentIds.Distinct()], user.DepartmentIds, token).ConfigureAwait(false) is { } invalid)
                    {
                        return invalid;
                    }

                    var previous = user.IsEnabled;
                    if (!previous && request.IsEnabled && await CheckQuotaAsync(token).ConfigureAwait(false) is { } full)
                    {
                        return full; // 重新启用同样占一个名额
                    }

                    var updated = user.Update(request.Name, departmentIds, request.IsEnabled, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(user, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);

                    if (previous != user.IsEnabled)
                    {
                        await SyncEnabledAsync(user.Id, user.IsEnabled, token).ConfigureAwait(false);
                        synced = (user.Id, previous);
                    }

                    return ToDto(user);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (AccountSyncFailedException failure)
        {
            return failure.Error;
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (UserRelationViolatedException)
        {
            return DepartmentInvalid();
        }
        catch when (synced is { } done)
        {
            // 提交失败：把登录账号恢复成原状态
            await accounts.SetEnabledAsync(done.UserId, done.Previous, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// 向新手机号发送换绑验证码（BE-103）。只检查用户存在且在数据范围内、新号码合法且不同于当前号码、未被占用（占用返回 422 <c>auth.phone.occupied</c>）。
    /// </summary>
    public async Task<Result<PhoneCodeSent>> SendPhoneChangeCodeAsync(
        Guid id, SendPhoneChangeCodeRequest request, string? clientIp, string? deviceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        var user = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        if (user is null || !CanSee(scope, user))
        {
            return AppError.NotFound();
        }

        // 用同一套规则预检新号码，错误与真正换绑时一致
        if (user.CheckNewPhone(request.NewPhone) is { } invalid)
        {
            return invalid;
        }

        return await phoneChanger.SendCodeAsync(tenantContext.TenantId!.Value, request.NewPhone!.Trim(), clientIp, deviceId, cancellationToken).ConfigureAwait(false); // RequireUser 已确认
    }

    /// <summary>
    /// 换绑手机号（BE-103，PRD F-A06）：校验新号码上的验证码 → 用户资料与登录账号都换成新号码，旧号码随即释放，可被新用户使用。
    /// 同一事务里先改资料，再让平台层校验验证码并换号；平台层失败则回滚资料，提交阶段才失败则把账号换回旧号码。
    /// 历史单据、操作日志按用户 ID 关联，不受影响；已有会话照常有效，下次登录用新号码。
    /// </summary>
    public async Task<Result<UserDto>> ChangePhoneAsync(Guid id, ChangePhoneRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return AppError.Validation(FieldError.Validation("code", "validation.required"));
        }

        var scope = await scopes.GetAsync(BaseDataDataScopes.User, cancellationToken).ConfigureAwait(false);
        string? oldPhone = null;
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<UserDto>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } user || !CanSee(scope, user))
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    var previous = user.Phone;
                    var changed = user.ChangePhone(request.NewPhone, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
                    if (changed.IsFailure)
                    {
                        return changed.Error;
                    }

                    repository.ExpectVersion(user, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);

                    var result = await phoneChanger.ChangeAsync(tenantContext.TenantId!.Value, user.Id, user.Phone, request.Code.Trim(), token).ConfigureAwait(false);
                    if (result.IsFailure)
                    {
                        throw new AccountSyncFailedException(result.Error);
                    }

                    oldPhone = previous;
                    return ToDto(user);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (AccountSyncFailedException failure)
        {
            return failure.Error;
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch when (oldPhone is not null)
        {
            // 提交失败：把登录账号换回旧号码，免得登录账号与用户资料不一致
            await phoneChanger.RevertAsync(id, oldPhone, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>用户数配额：已用 / 购买。</summary>
    public async Task<Result<UserQuotaDto>> GetQuotaAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var limit = await entitlements.GetUserLimitAsync(tenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false); // 上面已确认
        var used = await repository.ExecuteInTransactionAsync(repository.CountEnabledAsync, cancellationToken).ConfigureAwait(false);
        return new UserQuotaDto { Used = used, Limit = limit, CanAdd = limit is null || used < limit };
    }

    /// <summary>
    /// 新增或启用用户前检查名额（PRD F-O03）：先加租户级锁再计数，已用 ≥ 购买数则拒绝。购买数被调低到已用之下时不动现有用户，
    /// 只是在降到购买数以下之前不能新增或启用。必须在事务内调用。
    /// </summary>
    private async Task<AppError?> CheckQuotaAsync(CancellationToken cancellationToken)
    {
        if (await entitlements.GetUserLimitAsync(tenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false) is not { } limit) // 调用方已确认租户
        {
            return null;
        }

        await repository.LockQuotaAsync(cancellationToken).ConfigureAwait(false);
        var used = await repository.CountEnabledAsync(cancellationToken).ConfigureAwait(false);
        return used >= limit
            ? new AppError(UserErrors.LimitReached, new Dictionary<string, object?>(StringComparer.Ordinal) { ["used"] = used, ["limit"] = limit })
            : null;
    }

    private async Task SyncEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken)
    {
        var result = await accounts.SetEnabledAsync(userId, enabled, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw new AccountSyncFailedException(result.Error);
        }
    }

    /// <summary>所属部门必须存在（400 字段错误）；新选的（不在 <paramref name="current"/> 中的）不能是已停用的（422 <c>common.record.disabled</c>）。</summary>
    private async Task<AppError?> CheckDepartmentsAsync(IReadOnlyCollection<Guid> ids, IReadOnlyCollection<Guid> current, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return null;
        }

        var found = await repository.FindDepartmentsAsync(ids, cancellationToken).ConfigureAwait(false);
        if (found.Count != ids.Distinct().Count())
        {
            return DepartmentInvalid();
        }

        if (found.FirstOrDefault(department => !department.IsEnabled && !current.Contains(department.Id)) is { } disabled)
        {
            return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = disabled.Name });
        }

        return null;
    }

    private static UserDto ToDto(AppUser user) => new()
    {
        Id = user.Id,
        Account = user.Account,
        Name = user.Name,
        Phone = user.Phone,
        DepartmentIds = [.. user.DepartmentIds.Order()],
        IsEnabled = user.IsEnabled,
        IsTenantAdmin = user.IsTenantAdmin,
        Version = user.Version,
        CreatedAt = user.CreatedAt,
        UpdatedAt = user.UpdatedAt,
    };

    private static AppError ReadOnly(string field) =>
        new(PermErrors.FieldReadonly, new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = field });

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError DepartmentInvalid() =>
        AppError.Validation(FieldError.Validation(UserFields.DepartmentIds, "validation.reference_invalid"));

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    /// <summary>平台层账号同步失败：带着错误离开事务（回滚），由用例转换为响应。</summary>
    private sealed class AccountSyncFailedException(AppError error) : Exception("登录账号同步失败。")
    {
        public AppError Error { get; } = error;
    }
}
