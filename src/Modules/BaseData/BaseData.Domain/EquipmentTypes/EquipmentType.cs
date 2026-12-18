using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.EquipmentTypes;

/// <summary>
/// 设备类型（PRD F-B08），表 <c>basedata.equipment_type</c>：编码、名称、启用 / 停用状态，另有自定义字段（<see cref="Ext"/>）。
/// 租户可维护的设备分类选项（如「数控机床」「检测设备」），供设备档案选用；被设备引用后不可删除，只能停用。
/// </summary>
[Audited("basedata.equipment_type", LabelProperty = "Code")]
public sealed class EquipmentType : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    private EquipmentType()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>设备类型编号，租户内唯一；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    /// <summary>名称，如「尺寸超差」「表面划伤」，允许重复。</summary>
    public string Name { get; private set; } = "";

    /// <summary>状态，见 <see cref="EquipmentTypeStatuses"/>；停用后设备不能再选，已选它的设备保留引用。</summary>
    public string Status { get; private set; } = EquipmentTypeStatuses.Active;

    public bool IsEnabled => Status == EquipmentTypeStatuses.Active;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public static Result<EquipmentType> Create(string? code, string? name, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, EquipmentTypeFields.Code, code, CodeMaxLength);
        Validate(errors, name, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new EquipmentType
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // Validate 已保证非空
            Status = string.IsNullOrWhiteSpace(status) ? EquipmentTypeStatuses.Active : status,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改除编码外的全部字段。</summary>
    public Result Update(string? name, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Validate(errors, name, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Validate 已保证非空
        Status = string.IsNullOrWhiteSpace(status) ? Status : status;
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    private static void Validate(List<FieldError> errors, string? name, string? status)
    {
        Check(errors, EquipmentTypeFields.Name, name, NameMaxLength);
        if (!string.IsNullOrWhiteSpace(status) && !EquipmentTypeStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(EquipmentTypeFields.Status, "validation.option_invalid"));
        }
    }

    /// <summary>必填与最多字数，判定方法同契约 §4.3：只含空白视为未填；字数按 Unicode 码点计。</summary>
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

/// <summary>设备类型预置字段的键（契约 §3.2，camelCase，同时是值路径）。</summary>
public static class EquipmentTypeFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string Status = "status";
}

/// <summary>设备类型状态取值（显示名资源键 <c>enum.basedata.equipment_type_status.{值}</c>）：启用 / 停用。</summary>
public static class EquipmentTypeStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}
