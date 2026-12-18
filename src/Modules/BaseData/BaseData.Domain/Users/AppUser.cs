using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Users;

/// <summary>
/// 用户（PRD F-B09），表 <c>basedata.app_user</c>（<c>user</c> 是 PostgreSQL 保留字）。就是系统的登录账号，后台与微信端共用；
/// 登录凭证是手机号，平台层的「手机号 → 租户 + 用户」映射由 <c>ITenantUserAccountRegistry</c> 维护。
/// 账号（<see cref="Account"/>）只用于在系统内区分用户，<b>不用于登录</b>。
/// </summary>
[Audited("basedata.user", LabelProperty = "Name")]
public sealed partial class AppUser : ITenantOwned, IExtensible, IVersioned
{
    public const int AccountMaxLength = 50;

    public const int NameMaxLength = 50;

    /// <summary>租户管理员的预置账号与姓名（开通租户时自动生成）。</summary>
    public const string AdminAccount = "admin";

    public const string AdminName = "租户管理员";

    private AppUser()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>账号，租户内唯一，创建后不可修改。</summary>
    public string Account { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>手机号（11 位大陆号码），登录凭证；不可直接修改，只能经 <see cref="ChangePhone"/> 换绑（BE-103）。</summary>
    public string Phone { get; private set; } = "";

    /// <summary>
    /// 是否租户管理员：每个租户有且只有一个，开通租户时自动生成（<see cref="CreateTenantAdmin"/>），不能经普通新增创建、不能删除、不能停用。
    /// 库中以部分唯一索引保证至多一个。
    /// </summary>
    public bool IsTenantAdmin { get; private set; }

    /// <summary>状态，见 <see cref="UserStatuses"/>。停用后不能登录（F-A05）。</summary>
    public string Status { get; private set; } = UserStatuses.Active;

    public bool IsEnabled => Status == UserStatuses.Active;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>）。</summary>
    public uint Version { get; private set; }

    /// <summary>所属部门（多选，可为空），库中为 <c>uuid[]</c> 列（契约 1.3 <c>multiReference</c>）；没有外键，存在性与删除保护由用例保证。</summary>
    public Guid[] DepartmentIds { get; private set; } = [];

    public static Result<AppUser> Create(
        string? account, string? name, string? phone, IEnumerable<Guid> departmentIds, string? status, JsonObject ext, DateTimeOffset now, Guid operatorId)
    {
        ArgumentNullException.ThrowIfNull(departmentIds);
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        CheckStatus(errors, status);
        CheckText(errors, UserFields.Account, account, AccountMaxLength);
        CheckText(errors, UserFields.Name, name, NameMaxLength);
        CheckPhone(errors, phone);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            Account = account!.Trim(), // CheckText 已保证非空
            Name = name!.Trim(), // 同上
            Phone = phone!.Trim(), // CheckPhone 已保证非空
            Status = string.IsNullOrWhiteSpace(status) ? UserStatuses.Active : status,
            Ext = ext,
            DepartmentIds = [.. departmentIds.Distinct()],
            CreatedAt = now,
            CreatedBy = operatorId,
            UpdatedAt = now,
            UpdatedBy = operatorId,
        };
        return user;
    }

    /// <summary>创建租户管理员（只在租户开通时调用，每个租户一次）：账号 <c>admin</c>、姓名「租户管理员」，创建人记为它自己。</summary>
    public static Result<AppUser> CreateTenantAdmin(string? phone, DateTimeOffset now)
    {
        var errors = new List<FieldError>();
        CheckPhone(errors, phone);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var id = Guid.CreateVersion7();
        return new AppUser
        {
            Id = id,
            Account = AdminAccount,
            Name = AdminName,
            Phone = phone!.Trim(), // CheckPhone 已保证非空
            Status = UserStatuses.Active,
            IsTenantAdmin = true,
            CreatedAt = now,
            CreatedBy = id,
            UpdatedAt = now,
            UpdatedBy = id,
        };
    }

    /// <summary>修改姓名、所属部门与状态。租户管理员不能停用。账号、手机号不可修改（由调用方先行比对）。</summary>
    public Result Update(string? name, IEnumerable<Guid> departmentIds, string? status, JsonObject ext, DateTimeOffset now, Guid operatorId)
    {
        ArgumentNullException.ThrowIfNull(departmentIds);
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        CheckStatus(errors, status);
        CheckText(errors, UserFields.Name, name, NameMaxLength);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var nextStatus = string.IsNullOrWhiteSpace(status) ? Status : status;
        if (IsTenantAdmin && nextStatus != UserStatuses.Active)
        {
            return UserErrors.AdminProtected;
        }

        Name = name!.Trim(); // CheckText 已保证非空
        Status = nextStatus;
        Ext = ext;
        DepartmentIds = [.. departmentIds.Distinct()];
        UpdatedAt = now;
        UpdatedBy = operatorId;
        return Result.Ok();
    }

    /// <summary>
    /// 换绑手机号（BE-103，PRD F-A06）：新号码须是合法手机号且不同于当前号码。验证码与平台层账号换号由调用方负责；
    /// 变更前后的号码由操作日志拦截器记入 <c>basedata.user</c> 的修改日志（字段 <c>phone</c>，含操作人与时间）。租户管理员也可换绑，身份不变。
    /// </summary>
    public Result ChangePhone(string? newPhone, DateTimeOffset now, Guid operatorId)
    {
        if (CheckNewPhone(newPhone) is { } error)
        {
            return error;
        }

        Phone = newPhone!.Trim(); // CheckNewPhone 已保证非空
        UpdatedAt = now;
        UpdatedBy = operatorId;
        return Result.Ok();
    }

    /// <summary>新号码的规则（换绑与发送验证码前的预检共用）：合法手机号，且不同于当前号码。</summary>
    public AppError? CheckNewPhone(string? newPhone)
    {
        var errors = new List<FieldError>();
        CheckPhone(errors, newPhone, "newPhone");
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return string.Equals(newPhone!.Trim(), Phone, StringComparison.Ordinal) ? new AppError(UserErrors.PhoneUnchanged) : null; // CheckPhone 已保证非空
    }

    private static void CheckStatus(List<FieldError> errors, string? status)
    {
        if (!string.IsNullOrWhiteSpace(status) && !UserStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(UserFields.Status, "validation.option_invalid"));
        }
    }

    private static void CheckText(List<FieldError> errors, string key, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(FieldError.Validation(key, "validation.required"));
        }
        else if (value.Trim().EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }

    private static void CheckPhone(List<FieldError> errors, string? phone, string key = UserFields.Phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            errors.Add(FieldError.Validation(key, "validation.required"));
        }
        else if (!PhonePattern().IsMatch(phone.Trim()))
        {
            errors.Add(FieldError.Validation(key, "validation.pattern"));
        }
    }

    /// <summary>中国大陆手机号：11 位数字、以 1 开头（与登录一致，PRD F-A01）。</summary>
    [GeneratedRegex("^1[0-9]{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();
}

/// <summary>用户请求 / 响应字段键（camelCase，同时是字段错误的路径）。</summary>
public static class UserFields
{
    public const string Account = "account";

    public const string Name = "name";

    public const string Phone = "phone";

    public const string DepartmentIds = "departmentIds";

    public const string Status = "status";

    public const string IsTenantAdmin = "isTenantAdmin";
}

/// <summary>用户状态：启用 / 停用（停用后不能登录）。</summary>
public static class UserStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}
