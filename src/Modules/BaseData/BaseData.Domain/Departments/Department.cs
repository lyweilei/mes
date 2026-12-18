using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Departments;

/// <summary>
/// 部门（PRD F-B07），表 <c>basedata.department</c>。树形、层级不限：上级部门为空即顶级部门。
/// 负责人是用户（F-B09，BE-102 引入用户表前只保存其 ID，不建外键）。
/// </summary>
[Audited("basedata.department", LabelProperty = "Name")]
public sealed class Department : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    private Department()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>部门编码，租户内唯一，创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>上级部门；<see langword="null"/> 为顶级部门。</summary>
    public Guid? ParentDepartmentId { get; private set; }

    /// <summary>负责人（用户），单选，可空；不要求属于本部门。</summary>
    public Guid? LeaderUserId { get; private set; }

    /// <summary>状态，见 <see cref="DepartmentStatuses"/>。</summary>
    public string Status { get; private set; } = DepartmentStatuses.Active;

    public bool IsEnabled => Status == DepartmentStatuses.Active;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>）。</summary>
    public uint Version { get; private set; }

    public static Result<Department> Create(
        string? code, string? name, Guid? parentDepartmentId, Guid? leaderUserId, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        CheckStatus(errors, status);
        Check(errors, DepartmentFields.Code, code, CodeMaxLength);
        Check(errors, DepartmentFields.Name, name, NameMaxLength);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Department
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // 同上
            ParentDepartmentId = parentDepartmentId,
            LeaderUserId = leaderUserId,
            Status = string.IsNullOrWhiteSpace(status) ? DepartmentStatuses.Active : status,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改名称、上级、负责人与状态。编码不可修改；上级是否构成循环由调用方用 <see cref="DepartmentTree"/> 先行判定。</summary>
    public Result Update(string? name, Guid? parentDepartmentId, Guid? leaderUserId, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        CheckStatus(errors, status);
        Check(errors, DepartmentFields.Name, name, NameMaxLength);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Check 已保证非空
        ParentDepartmentId = parentDepartmentId;
        LeaderUserId = leaderUserId;
        Status = string.IsNullOrWhiteSpace(status) ? Status : status;
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    private static void CheckStatus(List<FieldError> errors, string? status)
    {
        if (!string.IsNullOrWhiteSpace(status) && !DepartmentStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(DepartmentFields.Status, "validation.option_invalid"));
        }
    }

    /// <summary>必填与最多字数：只含空白视为未填，字数按 Unicode 码点计（契约 §4.3）。</summary>
    private static void Check(List<FieldError> errors, string key, string? value, int maxLength)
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
}

/// <summary>部门请求 / 响应字段键（camelCase，同时是字段错误的路径）。</summary>
public static class DepartmentFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string ParentId = "parentId";

    public const string LeaderUserId = "leaderUserId";

    public const string Status = "status";
}

/// <summary>部门状态：启用 / 停用；停用后不能再被选为上级，已属于它的用户保留归属。</summary>
public static class DepartmentStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}
