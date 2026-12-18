using System.Globalization;
using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Equipments;

/// <summary>
/// 设备档案（PRD F-B08），表 <c>basedata.equipment</c>：编码、名称、型号、类型（引用设备类型）、购置日期、供应商、状态，另有自定义字段（<see cref="Ext"/>）与附件（说明书、照片）。
/// 本期只做档案，点检、维保不在范围。
/// </summary>
[Audited("basedata.equipment", LabelProperty = "Code")]
public sealed class Equipment : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    public const int ModelMaxLength = 100;

    public const int SupplierMaxLength = 100;

    private Equipment()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>设备编号，租户内唯一；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>型号，可空。</summary>
    public string? Model { get; private set; }

    /// <summary>设备类型（引用 <c>basedata.equipment_type</c>），可空。</summary>
    public Guid? TypeId { get; private set; }

    /// <summary>购置日期，可空。</summary>
    public DateOnly? PurchaseDate { get; private set; }

    /// <summary>供应商名称，可空；目前没有供应商档案，作为文本记录。</summary>
    public string? Supplier { get; private set; }

    /// <summary>状态，见 <see cref="EquipmentStatuses"/>。</summary>
    public string Status { get; private set; } = EquipmentStatuses.InUse;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public static Result<Equipment> Create(
        string? code, string? name, string? model, Guid? typeId, string? purchaseDate, string? supplier, string? status,
        JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, EquipmentFields.Code, code, CodeMaxLength, required: true);
        Validate(errors, name, model, purchaseDate, supplier, status, out var date);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Equipment
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // Validate 已保证非空
            Model = Normalize(model),
            TypeId = typeId,
            PurchaseDate = date,
            Supplier = Normalize(supplier),
            Status = string.IsNullOrWhiteSpace(status) ? EquipmentStatuses.InUse : status,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改除编码外的全部字段。</summary>
    public Result Update(
        string? name, string? model, Guid? typeId, string? purchaseDate, string? supplier, string? status,
        JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Validate(errors, name, model, purchaseDate, supplier, status, out var date);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Validate 已保证非空
        Model = Normalize(model);
        TypeId = typeId;
        PurchaseDate = date;
        Supplier = Normalize(supplier);
        Status = string.IsNullOrWhiteSpace(status) ? Status : status;
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    private static void Validate(
        List<FieldError> errors, string? name, string? model, string? purchaseDate, string? supplier, string? status, out DateOnly? date)
    {
        Check(errors, EquipmentFields.Name, name, NameMaxLength, required: true);
        Check(errors, EquipmentFields.Model, model, ModelMaxLength, required: false);
        Check(errors, EquipmentFields.Supplier, supplier, SupplierMaxLength, required: false);
        if (!string.IsNullOrWhiteSpace(status) && !EquipmentStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(EquipmentFields.Status, "validation.option_invalid"));
        }

        date = null;
        if (!string.IsNullOrWhiteSpace(purchaseDate))
        {
            if (DateOnly.TryParseExact(purchaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                date = parsed;
            }
            else
            {
                errors.Add(FieldError.Validation(EquipmentFields.PurchaseDate, "validation.date"));
            }
        }
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>必填与最多字数，判定方法同契约 §4.3：只含空白视为未填；字数按 Unicode 码点计。</summary>
    private static void Check(List<FieldError> errors, string key, string? value, int maxLength, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add(FieldError.Validation(key, "validation.required"));
            }
        }
        else if (value.Trim().EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }
}

/// <summary>设备预置字段的键（契约 §3.2，camelCase，同时是值路径）。</summary>
public static class EquipmentFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string Model = "model";

    public const string TypeId = "typeId";

    public const string PurchaseDate = "purchaseDate";

    public const string Supplier = "supplier";

    public const string Status = "status";
}

/// <summary>设备状态取值（显示名资源键 <c>enum.basedata.equipment_status.{值}</c>）：在用 / 维修 / 停用 / 报废。</summary>
public static class EquipmentStatuses
{
    public const string InUse = "in_use";

    public const string Repairing = "repairing";

    public const string Disabled = "disabled";

    public const string Scrapped = "scrapped";

    public static IReadOnlyList<string> All { get; } = [InUse, Repairing, Disabled, Scrapped];
}
