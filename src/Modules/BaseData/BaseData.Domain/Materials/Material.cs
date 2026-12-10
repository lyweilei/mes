using System.Text.Json.Nodes;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Materials;

/// <summary>
/// 物料（PRD F-B03），表 <c>basedata.material</c>。Phase 0 简化版只有编码、名称、单位文本（task.md BE-012），
/// 另有自定义字段（<see cref="Ext"/>）。M1 补全分类、物料属性、计量单位引用、状态等。
/// </summary>
public sealed class Material : ITenantOwned, IExtensible, IVersioned
{
    /// <summary>物料编码至多字数（与契约样例 <c>material.form.json</c> 一致）。</summary>
    public const int CodeMaxLength = 50;

    /// <summary>物料名称至多字数。</summary>
    public const int NameMaxLength = 100;

    /// <summary>单位至多字数。</summary>
    public const int UnitNameMaxLength = 20;

    private Material()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>物料编码，租户内唯一，物料唯一性只以它判定（F-B03）；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    /// <summary>物料名称，允许重复。</summary>
    public string Name { get; private set; } = "";

    /// <summary>计量单位（文本）。M1 改为引用计量单位（F-B01）。</summary>
    public string UnitName { get; private set; } = "";

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，由内核数据层映射，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public static Result<Material> Create(string? code, string? name, string? unitName, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, MaterialFields.Code, code, CodeMaxLength);
        Check(errors, MaterialFields.Name, name, NameMaxLength);
        Check(errors, MaterialFields.UnitName, unitName, UnitNameMaxLength);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Material
        {
            Id = Guid.CreateVersion7(),
            Code = code!, // Check 已保证非空
            Name = name!, // 同上
            UnitName = unitName!, // 同上
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改名称、单位与自定义字段值。编码不可修改。</summary>
    public Result Update(string? name, string? unitName, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, MaterialFields.Name, name, NameMaxLength);
        Check(errors, MaterialFields.UnitName, unitName, UnitNameMaxLength);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!; // Check 已保证非空
        UnitName = unitName!; // 同上
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    /// <summary>必填与最多字数，判定方法同契约 §4.3：只含空白视为未填；字数按 Unicode 码点计，不裁剪。</summary>
    private static void Check(List<FieldError> errors, string key, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(FieldError.Validation(key, "validation.required"));
        }
        else if (value.EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }
}

/// <summary>物料预置字段的键（契约 §3.2，camelCase，同时是值路径）。</summary>
public static class MaterialFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string UnitName = "unitName";
}
