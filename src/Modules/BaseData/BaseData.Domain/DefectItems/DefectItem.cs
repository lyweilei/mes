using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.DefectItems;

/// <summary>
/// 不良品项（PRD F-B11），表 <c>basedata.defect_item</c>：编码、名称、启用 / 停用状态，另有自定义字段（<see cref="Ext"/>）。
/// 只用于报工时按项区分不良数，不影响不良数的登记；被工序引用或已在报工中使用后不可删除，只能停用。
/// </summary>
[Audited("basedata.defect_item", LabelProperty = "Code")]
public sealed class DefectItem : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    private DefectItem()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>不良品项编号，租户内唯一；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    /// <summary>名称，如「尺寸超差」「表面划伤」，允许重复。</summary>
    public string Name { get; private set; } = "";

    /// <summary>状态，见 <see cref="DefectItemStatuses"/>；停用后工序不能再选，已选它的工序保留引用，但报工时不可再选。</summary>
    public string Status { get; private set; } = DefectItemStatuses.Active;

    public bool IsEnabled => Status == DefectItemStatuses.Active;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public static Result<DefectItem> Create(string? code, string? name, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, DefectItemFields.Code, code, CodeMaxLength);
        Validate(errors, name, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new DefectItem
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // Validate 已保证非空
            Status = string.IsNullOrWhiteSpace(status) ? DefectItemStatuses.Active : status,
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
        Check(errors, DefectItemFields.Name, name, NameMaxLength);
        if (!string.IsNullOrWhiteSpace(status) && !DefectItemStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(DefectItemFields.Status, "validation.option_invalid"));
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

/// <summary>不良品项预置字段的键（契约 §3.2，camelCase，同时是值路径）。</summary>
public static class DefectItemFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string Status = "status";
}

/// <summary>不良品项状态取值（显示名资源键 <c>enum.basedata.defect_item_status.{值}</c>）：启用 / 停用。</summary>
public static class DefectItemStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}
