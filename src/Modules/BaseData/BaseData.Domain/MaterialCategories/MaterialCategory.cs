using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.MaterialCategories;

/// <summary>
/// 物料分类（PRD F-B02），表 <c>basedata.material_category</c>，另有自定义字段（<see cref="Ext"/>）。树形、层级不限：上级分类为空即顶级分类。
/// 有子分类或物料的分类不可删除。
/// </summary>
[Audited("basedata.material_category", LabelProperty = "Code")]
public sealed partial class MaterialCategory : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    /// <summary>编码规则「分类段」取值的最大长度（与内核编码规则一致）。</summary>
    public const int CodeSegmentMaxLength = 30;

    private MaterialCategory()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>分类编码，租户内唯一，创建后不可修改；可由编码规则自动生成。</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>上级分类；<see langword="null"/> 为顶级分类。</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>
    /// 物料编码的分类段取值（PRD「物料编码规则（可选，供分类段使用）」）：该分类下的物料按编码规则生成编码时，分类段用它；
    /// 为空则用分类编码。允许字母、数字、<c>-_./</c>，最长 <see cref="CodeSegmentMaxLength"/>。
    /// </summary>
    public string? CodeSegment { get; private set; }

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>）。</summary>
    public uint Version { get; private set; }

    /// <summary>物料编码分类段实际使用的值：<see cref="CodeSegment"/>，没有则用分类编码。</summary>
    public string EffectiveCodeSegment => string.IsNullOrEmpty(CodeSegment) ? Code : CodeSegment;

    /// <summary>名称与分类段的校验（不含编码）：编码由规则自动生成时，先校验它们再取号，避免输入有误白白占用一个号。</summary>
    public static IReadOnlyList<FieldError> ValidateInput(string? name, string? codeSegment)
    {
        var errors = new List<FieldError>();
        Check(errors, MaterialCategoryFields.Name, name, NameMaxLength);
        if (!string.IsNullOrWhiteSpace(codeSegment) && !IsValidSegment(codeSegment.Trim()))
        {
            errors.Add(FieldError.Validation(MaterialCategoryFields.CodeSegment, "validation.pattern"));
        }

        return errors;
    }

    public static Result<MaterialCategory> Create(
        string? code, string? name, Guid? parentId, string? codeSegment, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, MaterialCategoryFields.Code, code, CodeMaxLength);
        errors.AddRange(ValidateInput(name, codeSegment));
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new MaterialCategory
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // 同上
            ParentId = parentId,
            CodeSegment = Normalize(codeSegment),
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改名称、上级与分类段。编码不可修改；上级是否构成循环由调用方用 <see cref="TreeRules"/> 先行判定。</summary>
    public Result Update(string? name, Guid? parentId, string? codeSegment, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = ValidateInput(name, codeSegment);
        if (errors.Count > 0)
        {
            return AppError.Validation([.. errors]);
        }

        Name = name!.Trim(); // ValidateInput 已保证非空
        ParentId = parentId;
        CodeSegment = Normalize(codeSegment);
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    private static string? Normalize(string? codeSegment) => string.IsNullOrWhiteSpace(codeSegment) ? null : codeSegment.Trim();

    private static bool IsValidSegment(string value) => value.Length <= CodeSegmentMaxLength && SegmentPattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9_\\-./]+$")]
    private static partial Regex SegmentPattern();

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

/// <summary>物料分类请求 / 响应字段键（camelCase，同时是字段错误的路径）。</summary>
public static class MaterialCategoryFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string ParentId = "parentId";

    public const string CodeSegment = "codeSegment";
}

/// <summary>物料分类的错误码（docs/standards/04 §5 basedata）。</summary>
public static class MaterialCategoryErrors
{
    public static readonly ErrorCode CircularParent = new("basedata.material_category.circular_parent", ErrorKind.BusinessRule);

    public static readonly ErrorCode HasChildren = new("basedata.material_category.has_children", ErrorKind.BusinessRule);
}
