using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Materials;

/// <summary>
/// 物料（PRD F-B03），表 <c>basedata.material</c>：编码、名称、规格型号、物料分类（引用 F-B02）、物料属性、
/// 计量单位（引用 F-B01）、默认工艺路线（引用 F-B05，仅自制件）、状态（经状态机流转，ADR 0092），另有自定义字段（<see cref="Ext"/>）。
/// </summary>
[Audited("basedata.material", LabelProperty = "Code")]
public sealed class Material : ITenantOwned, IExtensible, IVersioned
{
    /// <summary>物料编码至多字数（与契约样例 <c>material.form.json</c> 一致）。</summary>
    public const int CodeMaxLength = 50;

    /// <summary>物料名称至多字数。</summary>
    public const int NameMaxLength = 100;

    /// <summary>规格型号至多字数。</summary>
    public const int SpecMaxLength = 100;

    private Material()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>物料编码，租户内唯一，物料唯一性只以它判定（F-B03）；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    /// <summary>物料名称，允许重复。</summary>
    public string Name { get; private set; } = "";

    /// <summary>规格型号，允许重复，可空。</summary>
    public string? Spec { get; private set; }

    /// <summary>物料分类（F-B02），可空。</summary>
    public Guid? CategoryId { get; private set; }

    /// <summary>物料属性，见 <see cref="MaterialTypes"/>。</summary>
    public string MaterialType { get; private set; } = MaterialTypes.SelfMade;

    /// <summary>计量单位（F-B01）。已被 BOM、工艺路线或业务单据引用后不可修改（由用例经 <c>IMaterialReferences</c> 判定）。</summary>
    public Guid UomId { get; private set; }

    /// <summary>默认工艺路线（F-B05），仅自制件可设，可空；新选用时须为已生效的工艺路线，之后路线失效不影响已有引用。</summary>
    public Guid? DefaultRoutingId { get; private set; }

    /// <summary>状态，见 <see cref="MaterialStatuses"/>；只经状态机动作（启用 / 停用）变更；只有「启用」的物料可被 BOM、工艺路线及后续单据选用。</summary>
    public string Status { get; private set; } = MaterialStatuses.Draft;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，由内核数据层映射，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public static Result<Material> Create(
        string? code, string? name, string? spec, Guid? categoryId, string? materialType, Guid? uomId, Guid? defaultRoutingId,
        JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, MaterialFields.Code, code, CodeMaxLength);
        Validate(errors, name, spec, materialType, uomId);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Material
        {
            Id = Guid.CreateVersion7(),
            Code = code!, // Check 已保证非空
            Name = name!, // 同上
            Spec = string.IsNullOrWhiteSpace(spec) ? null : spec,
            CategoryId = categoryId,
            MaterialType = materialType!, // 同上
            UomId = uomId!.Value, // 同上
            DefaultRoutingId = defaultRoutingId,
            Status = MaterialStatuses.Draft,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改除编码、状态外的全部字段（状态只经 <see cref="SetStatus"/>）。计量单位能否修改、默认工艺路线是否可选由调用方先行判定。</summary>
    public Result Update(
        string? name, string? spec, Guid? categoryId, string? materialType, Guid? uomId, Guid? defaultRoutingId,
        JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Validate(errors, name, spec, materialType, uomId);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!; // Validate 已保证非空
        Spec = string.IsNullOrWhiteSpace(spec) ? null : spec;
        CategoryId = categoryId;
        MaterialType = materialType!; // 同上
        UomId = uomId!.Value;
        DefaultRoutingId = defaultRoutingId;
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    /// <summary>状态流转后写入新状态（流转是否合法由状态机判定，这里只校验取值）。</summary>
    public void SetStatus(string status, DateTimeOffset now, Guid userId)
    {
        if (!MaterialStatuses.All.Contains(status))
        {
            throw new ArgumentException($"未知的物料状态：{status}", nameof(status));
        }

        Status = status;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    private static void Validate(List<FieldError> errors, string? name, string? spec, string? materialType, Guid? uomId)
    {
        Check(errors, MaterialFields.Name, name, NameMaxLength);
        if (!string.IsNullOrWhiteSpace(spec) && spec.EnumerateRunes().Count() > SpecMaxLength)
        {
            errors.Add(FieldError.Validation(MaterialFields.Spec, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = SpecMaxLength }));
        }

        if (string.IsNullOrWhiteSpace(materialType))
        {
            errors.Add(FieldError.Validation(MaterialFields.MaterialType, "validation.required"));
        }
        else if (!MaterialTypes.All.Contains(materialType))
        {
            errors.Add(FieldError.Validation(MaterialFields.MaterialType, "validation.option_invalid"));
        }

        if (uomId is null)
        {
            errors.Add(FieldError.Validation(MaterialFields.UomId, "validation.required"));
        }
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

    public const string Spec = "spec";

    public const string CategoryId = "categoryId";

    public const string MaterialType = "materialType";

    public const string UomId = "uomId";

    public const string DefaultRoutingId = "defaultRoutingId";

    public const string Status = "status";
}

/// <summary>物料属性取值（显示名资源键 <c>enum.basedata.material_type.{值}</c>）。</summary>
public static class MaterialTypes
{
    public const string SelfMade = "self_made";

    public const string Purchased = "purchased";

    public const string Outsourced = "outsourced";

    public const string Phantom = "phantom";

    public static IReadOnlyList<string> All { get; } = [SelfMade, Purchased, Outsourced, Phantom];
}

/// <summary>物料状态取值（显示名资源键 <c>enum.basedata.material_status.{值}</c>）：草稿 / 启用 / 停用。</summary>
public static class MaterialStatuses
{
    public const string Draft = "draft";

    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Draft, Active, Disabled];
}

/// <summary>物料状态机的动作（显示名资源键 <c>action.basedata.material.{值}</c>）。</summary>
public static class MaterialActions
{
    /// <summary>启用：草稿 / 停用 → 启用。</summary>
    public const string Enable = "enable";

    /// <summary>停用：启用 → 停用。</summary>
    public const string Disable = "disable";
}
