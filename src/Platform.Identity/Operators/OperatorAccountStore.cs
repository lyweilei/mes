using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.Identity.Sessions;
using Platform.Kernel;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;

namespace Platform.Identity.Operators;

/// <summary>运营账号（读取）。</summary>
/// <param name="Id">账号 ID（运营令牌的 <c>sub</c>）。</param>
/// <param name="Phone">登录手机号。</param>
/// <param name="Name">姓名。</param>
/// <param name="Role"><c>super_admin</c> 或 <c>operator</c>。</param>
/// <param name="IsEnabled">是否启用。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="UpdatedAt">最近修改时间。</param>
public sealed record OperatorAccountDto(Guid Id, string Phone, string Name, string Role, bool IsEnabled, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>新增运营账号的请求体。<c>role</c> 缺省为运营人员。</summary>
/// <param name="Phone">11 位手机号。</param>
/// <param name="Name">姓名。</param>
/// <param name="Role">角色，缺省 <c>operator</c>。</param>
public sealed record CreateOperatorAccountRequest(string? Phone, string? Name, string? Role);

/// <summary>
/// 运营账号的读写（BE-401）。运营账号在平台层、不属于任何租户，经 BYPASSRLS 的 <see cref="SystemDbContext"/> 访问（方案 §3.6）。
/// 账号的变更与对应的平台操作日志放在同一次保存里。
/// </summary>
[PlatformOperation]
internal sealed class OperatorAccountStore(SystemDbContext db, SessionService sessions, OperatorAuditLogger audit, TimeProvider timeProvider)
{
    internal const int DefaultPageSize = 20;
    internal const int MaxPageSize = 200;
    internal const int MaxNameLength = 50;
    internal const string AccountTargetType = "operator_account";

    private const string UniqueViolation = "23505";

    public async Task<OperatorAccount?> FindActiveByPhoneAsync(string phone, CancellationToken cancellationToken) =>
        await db.Set<OperatorAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.Phone == phone && account.Status == OperatorAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);

    public async Task<OperatorAccount?> FindActiveByOpenIdAsync(string openId, CancellationToken cancellationToken) =>
        await db.Set<OperatorAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.WechatOpenId == openId && account.Status == OperatorAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);

    public async Task<OperatorAccount?> FindActiveByIdAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<OperatorAccount>().AsNoTracking()
            .SingleOrDefaultAsync(account => account.Id == id && account.Status == OperatorAccount.ActiveStatus, cancellationToken)
            .ConfigureAwait(false);

    public async Task<OperatorPage<OperatorAccountDto>> ListAsync(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var current = Math.Max(page ?? 1, 1);

        var query = db.Set<OperatorAccount>().AsNoTracking();
        var total = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await query
            .OrderBy(account => account.CreatedAt).ThenBy(account => account.Id)
            .Skip((current - 1) * size).Take(size)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new OperatorPage<OperatorAccountDto>([.. rows.Select(ToDto)], total, current, size);
    }

    /// <summary>新增运营账号。手机号在运营账号表内重复返回 <c>ops.account.phone_duplicated</c>（与租户用户的手机号互不影响）。</summary>
    public async Task<Result<OperatorAccountDto>> CreateAsync(Guid actorId, CreateOperatorAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<FieldError>();
        var phone = PhoneNumber.Normalize(request.Phone);
        if (phone is null)
        {
            errors.Add(FieldError.Validation("phone", string.IsNullOrWhiteSpace(request.Phone) ? "validation.required" : "validation.pattern"));
        }

        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (name.Length > MaxNameLength)
        {
            errors.Add(FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxNameLength }));
        }

        var role = string.IsNullOrWhiteSpace(request.Role) ? OperatorRoles.Operator : request.Role.Trim();
        if (!OperatorRoles.All.Contains(role, StringComparer.Ordinal))
        {
            errors.Add(FieldError.Validation("role", "validation.option_invalid"));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        // 校验通过后 phone、name 必不为空
        var account = NewAccount(phone!, name!, role, actorId);
        return await SaveNewAsync(account, actorId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 启用或停用。不能停用自己；停用最后一个启用的超级管理员也不行（<c>ops.account.last_super_admin</c>）：
    /// 停用操作以咨询锁串行化，并在同一事务里核对「除目标外仍有启用的超级管理员」，所以两个超级管理员同时互相停用时，后到的一个会被拒绝。
    /// 停用后该账号的全部会话立即失效，<b>对已停用的账号重复停用也会再次下线其会话</b>（上次下线中途失败时可以靠重试补上）；
    /// 重新启用不恢复会话，需重新登录。账号不存在返回 404。
    /// </summary>
    public async Task<Result<OperatorAccountDto>> SetEnabledAsync(Guid actorId, Guid id, bool enabled, CancellationToken cancellationToken)
    {
        if (!enabled && id == actorId)
        {
            return OperatorErrors.SelfDisable;
        }

        OperatorAccount account;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            await LockStatusAsync(cancellationToken).ConfigureAwait(false);

            var found = await db.Set<OperatorAccount>().SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                return AppError.NotFound();
            }

            account = found;
            var targetStatus = enabled ? OperatorAccount.ActiveStatus : OperatorAccount.DisabledStatus;
            if (account.Status != targetStatus)
            {
                if (!enabled
                    && account.Role == OperatorRoles.SuperAdmin
                    && !await db.Set<OperatorAccount>().AnyAsync(
                        item => item.Id != id && item.Role == OperatorRoles.SuperAdmin && item.Status == OperatorAccount.ActiveStatus,
                        cancellationToken).ConfigureAwait(false))
                {
                    return OperatorErrors.LastSuperAdmin;
                }

                account.Status = targetStatus;
                account.UpdatedAt = timeProvider.GetUtcNow();
                audit.Stage(actorId, new OperatorAuditEntry(enabled ? OperatorAuditActions.AccountEnable : OperatorAuditActions.AccountDisable, AccountTargetType, account.Id.ToString()));
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!enabled)
        {
            await sessions.RevokeAllAsync(account.Id, cancellationToken).ConfigureAwait(false);
        }

        return ToDto(account);
    }

    /// <summary>
    /// 登录成功后为运营账号开会话。与停用共用同一把锁，并在锁内复查账号仍启用：
    /// 停用先提交则这里返回 <see langword="null"/>（不开会话）；登录先开成则随后的停用会把它一并下线。所以不会出现「下线之后又建出新会话」。
    /// </summary>
    internal async Task<string?> StartSessionAsync(Guid accountId, SessionOrigin origin, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockStatusAsync(cancellationToken).ConfigureAwait(false);

        if (!await db.Set<OperatorAccount>().AnyAsync(item => item.Id == accountId && item.Status == OperatorAccount.ActiveStatus, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var sessionId = await sessions.StartAsync(accountId, origin, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return sessionId;
    }

    private Task<int> LockStatusAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('ops_account:status', 0))", cancellationToken);

    /// <summary>
    /// 部署时初始化首个超级管理员：已有任何超级管理员（含已停用的）则什么也不做，所以重复启动不会重复创建，
    /// 也不会在管理员被有意停用后又把它加回来。返回是否新建了账号。
    /// </summary>
    public async Task<bool> EnsureInitialSuperAdminAsync(string phone, string name, CancellationToken cancellationToken)
    {
        if (await db.Set<OperatorAccount>().AnyAsync(account => account.Role == OperatorRoles.SuperAdmin, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var account = NewAccount(phone, name, OperatorRoles.SuperAdmin, createdBy: null);
        var created = await SaveNewAsync(account, actorId: null, cancellationToken).ConfigureAwait(false);
        return created.IsSuccess;
    }

    private async Task<Result<OperatorAccountDto>> SaveNewAsync(OperatorAccount account, Guid? actorId, CancellationToken cancellationToken)
    {
        if (await db.Set<OperatorAccount>().AnyAsync(item => item.Phone == account.Phone, cancellationToken).ConfigureAwait(false))
        {
            return OperatorErrors.PhoneDuplicated;
        }

        db.Add(account);
        audit.Stage(actorId, new OperatorAuditEntry(OperatorAuditActions.AccountCreate, AccountTargetType, account.Id.ToString(), $"role={account.Role}"));
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // 并发新增同一手机号：唯一索引兜底
            db.ChangeTracker.Clear();
            return OperatorErrors.PhoneDuplicated;
        }

        return ToDto(account);
    }

    private OperatorAccount NewAccount(string phone, string name, string role, Guid? createdBy)
    {
        var now = timeProvider.GetUtcNow();
        return new OperatorAccount
        {
            Id = Guid.CreateVersion7(),
            Phone = phone,
            Name = name,
            Role = role,
            Status = OperatorAccount.ActiveStatus,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal static OperatorAccountDto ToDto(OperatorAccount account) =>
        new(account.Id, account.Phone, account.Name, account.Role, account.IsActive, account.CreatedAt, account.UpdatedAt);
}
