using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Accounts;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;
using RecordValues = Platform.Kernel.Records.RecordValues;

namespace BaseData.Application.Users;

/// <summary>
/// 用户用例（F-B09，BE-102）：读写、校验、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明用户自己的差异：字段映射（账号即编码、所属部门是多值引用）、所属部门必须存在且新选的不能已停用、
/// 启用名额、平台层登录账号同步（手机号 → 租户 + 用户，经 <see cref="ITenantUserAccountRegistry"/>，在 <see cref="BeforeSaveAsync"/> 里做，
/// 保存或提交失败由补偿动作撤销）、换绑手机号、候选 / 姓名解析。用户的数据范围由 <see cref="UserRowScope"/> 提供。
/// 规则：账号租户内唯一且不可改；手机号全平台唯一，创建后只能经换绑改；停用用户 = 停用其登录账号。
/// </summary>
public sealed class UserService(
    IUserRepository repository,
    ITenantUserAccountRegistry accounts,
    IAccountPhoneChanger phoneChanger,
    ITenantEntitlements entitlements,
    RecordServiceDependencies dependencies)
    : RecordService<AppUser>(repository, dependencies)
{
    private bool _wasEnabled;

    protected override string ObjectCode => UserObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(UserFields.Account),
        new(UserFields.Name),
        new(UserFields.Phone),
        new(UserFields.DepartmentIds, RecordInputKind.MultiReference),
        new(UserFields.Status),
    ];

    protected override RecordAccessors<AppUser> Accessors { get; } = new(item => item.Id, item => item.Account, item => item.Version, item => item.Ext, UserFields.Account);

    protected override bool ChecksReferences => true;

    private ITenantContext TenantContext => Dependencies.TenantContext;

    /// <summary>
    /// 用户候选（只要登录，ADR 0066）：只含启用的用户，标签为姓名，<c>attrs.account</c> 带出账号以区分重名；不受用户数据范围限制，
    /// 也不返回手机号、部门等其他字段。供审批转交等「选一个同事」场景，这类场景的操作人通常没有查看用户的权限。
    /// </summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!TenantContext.IsResolved)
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
        if (!TenantContext.IsResolved)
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

    /// <summary>
    /// 开通租户时创建租户管理员（PRD F-A07；<c>OnTenantProvisionedAsync</c> 调用）。调用方须已把租户上下文设为新租户（没有用户）。
    /// <b>幂等</b>：本租户已有管理员则直接返回其用户 ID（BE-402 要求开通失败可重试不重复）。不占名额，不走记录接口。
    /// </summary>
    public async Task<Result<Guid>> ProvisionTenantAdminAsync(string adminPhone, CancellationToken cancellationToken)
    {
        if (!TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (await repository.ExecuteInTransactionAsync(repository.FindTenantAdminIdAsync, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        var created = AppUser.CreateTenantAdmin(adminPhone, Dependencies.Time.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        var user = created.Value;
        var registered = false;
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<Guid>>(
                async token =>
                {
                    repository.Add(user);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);

                    // 手机号全平台唯一由平台层判定；失败则回滚本事务（异常离开事务即回滚）
                    var registration = await accounts.RegisterAsync(TenantContext.TenantId!.Value, user.Id, user.Phone, token).ConfigureAwait(false); // 调用方已确认租户
                    if (registration.IsFailure)
                    {
                        throw new AccountSyncFailedException(registration.Error);
                    }

                    registered = true;
                    return user.Id;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (AccountSyncFailedException failure)
        {
            return failure.Error;
        }
        catch (TenantAdminDuplicatedException)
        {
            return CommonErrors.RequestDuplicated; // 并发开通：另一个请求已创建管理员
        }
        catch when (registered)
        {
            // 提交失败：撤销刚登记的账号，免得手机号被一个不存在的用户占着
            await accounts.UnregisterAsync(user.Id, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    protected override Result<AppUser> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        // 租户管理员只能由开通租户生成（ProvisionTenantAdminAsync），普通新增永远是普通用户
        AppUser.Create(code, input.Text(UserFields.Name), input.Text(UserFields.Phone), input.References(UserFields.DepartmentIds), input.Text(UserFields.Status), ext, now, userId);

    protected override Result UpdateEntity(AppUser item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        _wasEnabled = item.IsEnabled;
        return item.Update(
            input.Has(UserFields.Name) ? input.Text(UserFields.Name) : item.Name,
            input.Has(UserFields.DepartmentIds) ? input.References(UserFields.DepartmentIds) : item.DepartmentIds,
            input.Has(UserFields.Status) ? input.Text(UserFields.Status) : item.Status,
            ext,
            now,
            userId);
    }

    protected override void WriteValues(AppUser item, RecordValueWriter writer)
    {
        writer.Add(UserFields.Account, item.Account);
        writer.Add(UserFields.Name, item.Name);
        writer.Add(UserFields.Phone, item.Phone);
        writer.Add(UserFields.DepartmentIds, item.DepartmentIds);
        writer.Add(UserFields.Status, item.Status);
        writer.Add(UserFields.IsTenantAdmin, item.IsTenantAdmin);
    }

    /// <summary>所属部门必须存在（400 字段错误）；新选的（不在原值中的）不能是已停用的（422 <c>common.record.disabled</c>）。</summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, AppUser? existing, CancellationToken cancellationToken)
    {
        var ids = input.Has(UserFields.DepartmentIds) || existing is null ? input.References(UserFields.DepartmentIds) : existing.DepartmentIds;
        if (ids.Count == 0)
        {
            return Result.Ok();
        }

        var distinct = ids.Distinct().ToList();
        var found = await repository.FindDepartmentsAsync(distinct, cancellationToken).ConfigureAwait(false);
        if (found.Count != distinct.Count)
        {
            return DepartmentInvalid();
        }

        var current = existing?.DepartmentIds ?? [];
        if (found.FirstOrDefault(department => !department.IsEnabled && !current.Contains(department.Id)) is { } disabled)
        {
            return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = disabled.Name });
        }

        return Result.Ok();
    }

    /// <summary>
    /// 保存前（事务内）：新增启用的用户或重新启用要占一个名额（租户管理员除外，它不走这里）；新增登记登录账号，状态变化同步登录账号。
    /// 平台层在另一个库上下文里，不在本事务内：这里先于保存执行，保存或提交失败由补偿动作撤销。
    /// </summary>
    protected override async Task<Result<Func<CancellationToken, Task>>> BeforeSaveAsync(AppUser item, bool isNew, CancellationToken cancellationToken)
    {
        // 引用检查在另一个事务里，部门可能在这之后被删除：在保存事务内锁住部门行并再确认一次存在
        if (item.DepartmentIds.Length > 0)
        {
            var distinct = item.DepartmentIds.Distinct().ToList();
            if (await repository.LockDepartmentsAsync(distinct, cancellationToken).ConfigureAwait(false) != distinct.Count)
            {
                return DepartmentInvalid();
            }
        }

        if ((isNew || !_wasEnabled) && item.IsEnabled && await CheckQuotaAsync(cancellationToken).ConfigureAwait(false) is { } full)
        {
            return full;
        }

        if (isNew)
        {
            var registration = await accounts.RegisterAsync(TenantContext.TenantId!.Value, item.Id, item.Phone, cancellationToken).ConfigureAwait(false); // RequireUser 已确认
            if (registration.IsFailure)
            {
                return registration.Error;
            }

            if (!item.IsEnabled)
            {
                var disabled = await accounts.SetEnabledAsync(item.Id, false, cancellationToken).ConfigureAwait(false);
                if (disabled.IsFailure)
                {
                    await accounts.UnregisterAsync(item.Id, CancellationToken.None).ConfigureAwait(false);
                    return disabled.Error;
                }
            }

            return Result.Ok<Func<CancellationToken, Task>>(token => accounts.UnregisterAsync(item.Id, token));
        }

        if (_wasEnabled == item.IsEnabled)
        {
            return Result.Ok(NoCompensation);
        }

        var synced = await accounts.SetEnabledAsync(item.Id, item.IsEnabled, cancellationToken).ConfigureAwait(false);
        if (synced.IsFailure)
        {
            return synced.Error;
        }

        var previous = _wasEnabled;
        return Result.Ok<Func<CancellationToken, Task>>(token => accounts.SetEnabledAsync(item.Id, previous, token));
    }

    /// <summary>所属部门的显示名：与 <c>departmentIds</c> 一一对应，库里已不存在的显示 ID。</summary>
    protected override async Task AddDisplayAsync(AppUser item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (item.DepartmentIds.Length == 0 || !fields.Fields.Any(field => field.Key == UserFields.DepartmentIds))
        {
            return;
        }

        var found = (await repository.FindDepartmentsAsync(item.DepartmentIds, cancellationToken).ConfigureAwait(false)).ToDictionary(department => department.Id, department => department.Name);
        display[UserFields.DepartmentIds] = JsonSerializer.SerializeToElement(item.DepartmentIds.Select(id => found.TryGetValue(id, out var name) ? name : id.ToString("D")));
    }

    protected override AppError? TranslateSaveFailure(Exception exception) => exception switch
    {
        TenantAdminDuplicatedException => new AppError(CommonErrors.RequestDuplicated),
        _ => null,
    };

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

        var user = await repository.ExecuteInTransactionAsync(
            async token => await repository.FindAsync(id, token).ConfigureAwait(false) is { } found && await IsVisibleAsync(id, token).ConfigureAwait(false) ? found : null,
            cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AppError.NotFound();
        }

        // 用同一套规则预检新号码，错误与真正换绑时一致
        if (user.CheckNewPhone(request.NewPhone) is { } invalid)
        {
            return invalid;
        }

        return await phoneChanger.SendCodeAsync(TenantContext.TenantId!.Value, request.NewPhone!.Trim(), clientIp, deviceId, cancellationToken).ConfigureAwait(false); // RequireUser 已确认
    }

    /// <summary>
    /// 换绑手机号（BE-103，PRD F-A06）：校验新号码上的验证码 → 用户资料与登录账号都换成新号码，旧号码随即释放，可被新用户使用。
    /// 同一事务里先改资料，再让平台层校验验证码并换号；平台层失败则回滚资料，提交阶段才失败则把账号换回旧号码。
    /// 历史单据、操作日志按用户 ID 关联，不受影响；已有会话照常有效，下次登录用新号码。
    /// </summary>
    public async Task<Result<RecordData>> ChangePhoneAsync(Guid id, ChangePhoneRequest request, CancellationToken cancellationToken)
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

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        string? oldPhone = null;
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } user || !await IsVisibleAsync(id, token).ConfigureAwait(false))
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    var previous = user.Phone;
                    var changed = user.ChangePhone(request.NewPhone, Dependencies.Time.GetUtcNow(), TenantContext.UserId!.Value); // RequireUser 已确认
                    if (changed.IsFailure)
                    {
                        return changed.Error;
                    }

                    repository.ExpectVersion(user, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);

                    var result = await phoneChanger.ChangeAsync(TenantContext.TenantId!.Value, user.Id, user.Phone, request.Code.Trim(), token).ConfigureAwait(false);
                    if (result.IsFailure)
                    {
                        throw new AccountSyncFailedException(result.Error);
                    }

                    oldPhone = previous;
                    return await ToRecordAsync(user, fields, token).ConfigureAwait(false);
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
        if (!TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var limit = await entitlements.GetUserLimitAsync(TenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false); // 上面已确认
        var used = await repository.ExecuteInTransactionAsync(repository.CountEnabledAsync, cancellationToken).ConfigureAwait(false);
        return new UserQuotaDto { Used = used, Limit = limit, CanAdd = limit is null || used < limit };
    }

    /// <summary>
    /// 新增或启用用户前检查名额（PRD F-O03）：先加租户级锁再计数，已用 ≥ 购买数则拒绝。购买数被调低到已用之下时不动现有用户，
    /// 只是在降到购买数以下之前不能新增或启用。必须在事务内调用。
    /// </summary>
    private async Task<AppError?> CheckQuotaAsync(CancellationToken cancellationToken)
    {
        if (await entitlements.GetUserLimitAsync(TenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false) is not { } limit) // 调用方已确认租户
        {
            return null;
        }

        await repository.LockQuotaAsync(cancellationToken).ConfigureAwait(false);
        var used = await repository.CountEnabledAsync(cancellationToken).ConfigureAwait(false);
        return used >= limit
            ? new AppError(UserErrors.LimitReached, new Dictionary<string, object?>(StringComparer.Ordinal) { ["used"] = used, ["limit"] = limit })
            : null;
    }

    private static AppError DepartmentInvalid() =>
        AppError.Validation(FieldError.Validation(UserFields.DepartmentIds, "validation.reference_invalid"));

    /// <summary>平台层账号同步失败：带着错误离开事务（回滚），由用例转换为响应。</summary>
    private sealed class AccountSyncFailedException(AppError error) : Exception("登录账号同步失败。")
    {
        public AppError Error { get; } = error;
    }
}
