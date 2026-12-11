using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Kernel.Auditing;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions.Domain;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 角色管理用例（F-K07）：角色增删改、复制、设置成员。一个命令一个事务；每次变更写一条结构化日志
/// （权限变更同时记入操作日志 <c>RoleAudit</c>，BE-108）。权限即时生效：本服务不缓存任何东西。
/// </summary>
internal sealed partial class RoleService(
    PermissionsDbContext db,
    PermissionCatalog catalog,
    IOrganizationDirectory organization,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    ILogger<RoleService> logger)
{
    public async Task<Result<IReadOnlyList<RoleSummaryDto>>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var roles = await db.ExecuteInTransactionAsync<IReadOnlyList<RoleSummaryDto>>(
            async token =>
            {
                var items = await db.Roles.AsNoTracking()
                    .OrderBy(role => role.PresetKey == null).ThenBy(role => role.CreatedAt)
                    .Select(role => new { Role = role, UserCount = role.Users.Count })
                    .ToListAsync(token).ConfigureAwait(false);
                return [.. items.Select(item => ToSummary(item.Role, item.UserCount))];
            },
            cancellationToken).ConfigureAwait(false);
        return Result.Ok(roles);
    }

    public async Task<Result<RoleDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var role = await db.ExecuteInTransactionAsync(token => FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return role is null ? AppError.NotFound() : ToDto(role);
    }

    public async Task<Result<RoleDto>> CreateAsync(SaveRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var spec = ParseSpec(request);
        if (spec.IsFailure)
        {
            return spec.Error;
        }

        return await SaveNewAsync(spec.Value, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<RoleDto>> UpdateAsync(Guid id, SaveRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (request.Version is not { } version)
        {
            return AppError.Validation(FieldError.Validation("version", "validation.required"));
        }

        var parsed = ParseSpec(request);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result<RoleDto>>(
                async token =>
                {
                    if (await FindAsync(id, token, track: true).ConfigureAwait(false) is not { } role)
                    {
                        return AppError.NotFound();
                    }

                    var before = RoleAudit.Snapshot(role);
                    var updated = role.Update(parsed.Value, timeProvider.GetUtcNow(), tenantContext.UserId);
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    if (await NameTakenAsync(role.Name, role.Id, token).ConfigureAwait(false))
                    {
                        return NameDuplicated(role.Name);
                    }

                    db.ExpectVersion(role, version);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    await RoleAudit.WriteAsync(db, AuditActions.Update, role.Id, role.Name, before, RoleAudit.Snapshot(role), token).ConfigureAwait(false);
                    LogChanged(logger, "update", role.Id, role.Name, tenantContext.UserId);
                    return ToDto(role);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            return NameDuplicated(request.Name ?? "");
        }
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await FindAsync(id, token, track: true).ConfigureAwait(false) is not { } role)
                    {
                        return AppError.NotFound();
                    }

                    if (role.IsPreset)
                    {
                        return PermErrors.PresetRoleReadonly;
                    }

                    var snapshot = RoleAudit.Snapshot(role);
                    db.Roles.Remove(role);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    await RoleAudit.WriteAsync(db, AuditActions.Delete, role.Id, role.Name, snapshot, null, token).ConfigureAwait(false);
                    LogChanged(logger, "delete", role.Id, role.Name, tenantContext.UserId);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return AppError.NotFound(); // 并发删除：已经不存在
        }
    }

    public async Task<Result<RoleDto>> CopyAsync(Guid id, CopyRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var source = await db.ExecuteInTransactionAsync(token => FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return AppError.NotFound();
        }

        // 管理员预置角色隐含全部权限，复制时展开成当前目录的全部项（复制出来的是普通角色，没有隐含权限）
        var permissions = source.IsAdmin ? [.. catalog.Items.Select(item => item.Definition.Code)] : source.Permissions.Select(item => item.PermissionCode).ToList();
        var spec = new RoleSpec(
            request.Name,
            source.Description,
            source.DefaultScope,
            permissions,
            [.. source.DataScopes.Select(item => new RoleDataScopeItem(item.ObjectCode, item.Scope))],
            [.. source.FieldRules.Select(item => new RoleFieldRuleItem(item.ObjectCode, item.FieldKey, item.Access))]);
        return await SaveNewAsync(spec, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<RoleDto>> SetUsersAsync(Guid id, SetRoleUsersRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (request.Version is not { } version)
        {
            return AppError.Validation(FieldError.Validation("version", "validation.required"));
        }

        var wanted = (request.UserIds ?? []).ToHashSet();
        try
        {
            return await db.ExecuteInTransactionAsync<Result<RoleDto>>(
                async token =>
                {
                    if (await FindAsync(id, token, track: true).ConfigureAwait(false) is not { } role)
                    {
                        return AppError.NotFound();
                    }

                    if (role.IsPreset)
                    {
                        return PermErrors.PresetRoleReadonly;
                    }

                    var existing = await organization.GetExistingUserIdsAsync([.. wanted], token).ConfigureAwait(false);
                    var missing = wanted.Where(userId => !existing.Contains(userId)).ToList();
                    if (missing.Count > 0)
                    {
                        return AppError.Validation(FieldError.Validation("userIds", "validation.reference_invalid"));
                    }

                    var before = RoleAudit.Snapshot(role);
                    db.ExpectVersion(role, version);
                    var changed = role.SetUsers(wanted, timeProvider.GetUtcNow(), tenantContext.UserId);
                    if (changed.IsFailure)
                    {
                        return changed.Error;
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    await RoleAudit.WriteAsync(db, AuditActions.Update, role.Id, role.Name, before, RoleAudit.Snapshot(role), token).ConfigureAwait(false);
                    LogChanged(logger, "set_users", role.Id, role.Name, tenantContext.UserId);
                    return ToDto(role);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    private static bool IsNameConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PermissionsDbContext.RoleNameIndex };

    private static AppError NameDuplicated(string name) =>
        new(PermErrors.RoleNameDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name });

    private static RoleSummaryDto ToSummary(Role role, int userCount) => new()
    {
        Id = role.Id,
        Name = role.Name,
        NameKey = role.IsPreset ? role.Name : null,
        Description = role.Description,
        IsPreset = role.IsPreset,
        PresetKey = role.PresetKey,
        UserCount = userCount,
        Version = role.Version,
    };

    private RoleDto ToDto(Role role) => new()
    {
        Id = role.Id,
        Name = role.Name,
        NameKey = role.IsPreset ? role.Name : null,
        Description = role.Description,
        IsPreset = role.IsPreset,
        PresetKey = role.PresetKey,
        DefaultScope = PermissionsDbContext.ScopeToStore(role.DefaultScope),
        Permissions = role.IsAdmin
            ? [.. catalog.Items.Select(item => item.Definition.Code).Order(StringComparer.Ordinal)]
            : [.. role.Permissions.Select(item => item.PermissionCode).Order(StringComparer.Ordinal)],
        DataScopes = [.. role.DataScopes.OrderBy(item => item.ObjectCode, StringComparer.Ordinal).Select(item => new DataScopeRuleDto { ObjectCode = item.ObjectCode, Scope = PermissionsDbContext.ScopeToStore(item.Scope) })],
        FieldRules = [.. role.FieldRules.OrderBy(item => item.ObjectCode, StringComparer.Ordinal).ThenBy(item => item.FieldKey, StringComparer.Ordinal)
            .Select(item => new FieldRuleDto { ObjectCode = item.ObjectCode, FieldKey = item.FieldKey, Access = PermissionsDbContext.AccessToStore(item.Access) })],
        UserIds = [.. role.Users.Select(item => item.UserId).Order()],
        Version = role.Version,
    };

    private async Task<Result<RoleDto>> SaveNewAsync(RoleSpec spec, CancellationToken cancellationToken)
    {
        try
        {
            return await db.ExecuteInTransactionAsync<Result<RoleDto>>(
                async token =>
                {
                    var created = Role.Create(spec, timeProvider.GetUtcNow(), tenantContext.UserId);
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }

                    var role = created.Value;
                    if (await NameTakenAsync(role.Name, role.Id, token).ConfigureAwait(false))
                    {
                        return NameDuplicated(role.Name);
                    }

                    db.Roles.Add(role);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    await RoleAudit.WriteAsync(db, AuditActions.Create, role.Id, role.Name, null, RoleAudit.Snapshot(role), token).ConfigureAwait(false);
                    LogChanged(logger, "create", role.Id, role.Name, tenantContext.UserId);
                    return ToDto(role);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            return NameDuplicated(spec.Name ?? "");
        }
    }

    private Task<bool> NameTakenAsync(string name, Guid exceptId, CancellationToken cancellationToken) =>
        db.Roles.AnyAsync(role => role.Name == name && role.Id != exceptId, cancellationToken);

    private Task<Role?> FindAsync(Guid id, CancellationToken cancellationToken, bool track = false)
    {
        var query = db.Roles
            .Include(role => role.Permissions)
            .Include(role => role.Users)
            .Include(role => role.DataScopes)
            .Include(role => role.FieldRules)
            .AsSplitQuery();
        return (track ? query : query.AsNoTracking()).SingleOrDefaultAsync(role => role.Id == id, cancellationToken);
    }

    /// <summary>请求 → 内容；权限项、业务对象、范围、字段规则取值不合法时返回字段级错误。</summary>
    private Result<RoleSpec> ParseSpec(SaveRoleRequest request)
    {
        var errors = new List<FieldError>();

        var scope = DataScopeKind.Self;
        if (request.DefaultScope is { } defaultScope && !TryParseScope(defaultScope, out scope))
        {
            errors.Add(FieldError.Validation("defaultScope", "validation.option_invalid"));
        }

        var permissions = (request.Permissions ?? []).Distinct(StringComparer.Ordinal).ToList();
        foreach (var (code, index) in permissions.Select((code, index) => (code, index)).Where(pair => !catalog.Contains(pair.code)))
        {
            errors.Add(FieldError.Validation($"permissions[{index}]", "validation.option_invalid"));
        }

        var scopes = new List<RoleDataScopeItem>();
        foreach (var (item, index) in (request.DataScopes ?? []).Select((item, index) => (item, index)))
        {
            if (!catalog.ObjectCodes.Contains(item.ObjectCode, StringComparer.Ordinal))
            {
                errors.Add(FieldError.Validation($"dataScopes[{index}].objectCode", "validation.option_invalid"));
            }
            else if (!TryParseScope(item.Scope, out var itemScope))
            {
                errors.Add(FieldError.Validation($"dataScopes[{index}].scope", "validation.option_invalid"));
            }
            else
            {
                scopes.Add(new RoleDataScopeItem(item.ObjectCode, itemScope));
            }
        }

        var rules = new List<RoleFieldRuleItem>();
        foreach (var (item, index) in (request.FieldRules ?? []).Select((item, index) => (item, index)))
        {
            if (!catalog.ObjectCodes.Contains(item.ObjectCode, StringComparer.Ordinal))
            {
                errors.Add(FieldError.Validation($"fieldRules[{index}].objectCode", "validation.option_invalid"));
            }
            else if (string.IsNullOrWhiteSpace(item.FieldKey) || item.FieldKey.Length > 100)
            {
                errors.Add(FieldError.Validation($"fieldRules[{index}].fieldKey", "validation.option_invalid"));
            }
            else if (item.Access is not ("hidden" or "readonly"))
            {
                errors.Add(FieldError.Validation($"fieldRules[{index}].access", "validation.option_invalid"));
            }
            else
            {
                rules.Add(new RoleFieldRuleItem(item.ObjectCode, item.FieldKey, PermissionsDbContext.AccessFromStore(item.Access)));
            }
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new RoleSpec(request.Name, request.Description, scope, permissions, scopes, rules);
    }

    private static bool TryParseScope(string value, out DataScopeKind scope)
    {
        scope = DataScopeKind.Self;
        try
        {
            scope = PermissionsDbContext.ScopeFromStore(value);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "权限变更：{Action} 角色 {RoleId}（{RoleName}），操作人 {UserId}")]
    private static partial void LogChanged(ILogger logger, string action, Guid roleId, string roleName, Guid? userId);
}
