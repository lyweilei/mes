using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;
using Platform.Kernel.Quantities;

namespace BaseData.Domain.Units;

/// <summary>
/// 计量单位（PRD F-B01），表 <c>basedata.unit</c>：编码、名称、精度位数（0–6）、取舍规则、启用 / 停用，另有自定义字段（<see cref="Ext"/>）。
/// 全系统不做单位换算。精度与取舍规则修改后只影响之后的录入与计算（历史数据不回改）。
/// </summary>
[Audited("basedata.unit", LabelProperty = "Code")]
public sealed class Unit : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 20;

    public const int NameMaxLength = 50;

    private Unit()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>单位编码，租户内唯一，创建后不可修改（如 PCS）。</summary>
    public string Code { get; private set; } = "";

    /// <summary>单位名称（如「个」）。租户自己的数据，直接存文本。</summary>
    public string Name { get; private set; } = "";

    /// <summary>精度位数 0–6。</summary>
    public int Scale { get; private set; }

    public RoundingRule Rounding { get; private set; }

    /// <summary>状态，见 <see cref="UnitStatuses"/>；停用后物料不能再选，已选它的物料保留引用。</summary>
    public string Status { get; private set; } = UnitStatuses.Active;

    public bool IsEnabled => Status == UnitStatuses.Active;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>创建人；开通租户时预置的单位没有用户。</summary>
    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>）。</summary>
    public uint Version { get; private set; }

    /// <summary>按本单位的精度与取舍规则舍入数量（调用内核统一实现）。</summary>
    public decimal Round(decimal value) => QuantityRounding.Round(value, Scale, Rounding);

    public static Result<Unit> Create(
        string? code, string? name, int? scale, string? rounding, string? status, JsonObject ext, DateTimeOffset now, Guid? userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, UnitFields.Code, code, CodeMaxLength);
        Check(errors, UnitFields.Name, name, NameMaxLength);
        var rule = CheckQuantityRules(errors, scale, rounding);
        CheckStatus(errors, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Unit
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // 同上
            Scale = scale!.Value, // CheckQuantityRules 已保证
            Rounding = rule!.Value,
            Status = string.IsNullOrWhiteSpace(status) ? UnitStatuses.Active : status,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改名称、精度、取舍规则与状态；编码不可修改。</summary>
    public Result Update(string? name, int? scale, string? rounding, string? status, JsonObject ext, DateTimeOffset now, Guid? userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, UnitFields.Name, name, NameMaxLength);
        var rule = CheckQuantityRules(errors, scale, rounding);
        CheckStatus(errors, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Check 已保证非空
        Scale = scale!.Value;
        Rounding = rule!.Value;
        Status = string.IsNullOrWhiteSpace(status) ? Status : status;
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    private static RoundingRule? CheckQuantityRules(List<FieldError> errors, int? scale, string? rounding)
    {
        if (scale is null)
        {
            errors.Add(FieldError.Validation(UnitFields.Scale, "validation.required"));
        }
        else if (!QuantityRounding.IsValidScale(scale.Value))
        {
            errors.Add(scale < 0
                ? FieldError.Validation(UnitFields.Scale, "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 0 })
                : FieldError.Validation(UnitFields.Scale, "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = QuantityRounding.MaxScale }));
        }

        if (string.IsNullOrWhiteSpace(rounding))
        {
            errors.Add(FieldError.Validation(UnitFields.Rounding, "validation.required"));
            return null;
        }

        var rule = QuantityRounding.FromWire(rounding);
        if (rule is null)
        {
            errors.Add(FieldError.Validation(UnitFields.Rounding, "validation.option_invalid"));
        }

        return rule;
    }

    private static void CheckStatus(List<FieldError> errors, string? status)
    {
        if (!string.IsNullOrWhiteSpace(status) && !UnitStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(UnitFields.Status, "validation.option_invalid"));
        }
    }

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

/// <summary>计量单位请求 / 响应字段键。</summary>
public static class UnitFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string Scale = "scale";

    public const string Rounding = "rounding";

    public const string Status = "status";
}

/// <summary>计量单位状态：启用 / 停用；停用后物料不能再选，已选它的物料保留引用。</summary>
public static class UnitStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}

/// <summary>取舍规则的传输值（与 <c>QuantityRounding</c> 的线上取值一致）。</summary>
public static class UnitRoundings
{
    public static IReadOnlyList<string> All { get; } = ["half_up", "up", "down"];
}
