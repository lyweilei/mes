using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.MultiTenancy;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.Domain;

/// <summary>
/// 自定义字段定义（F-K01），表 <c>kernel.field_definition</c>。值存在业务表的 <c>ext jsonb</c> 中，键为 <see cref="Code"/>。
/// </summary>
/// <remarks>
/// 兼容规则（方案 §11.1，ADR 0009）在这里定义一次：编码与类型创建后不可改；删除只标记 <c>deleted</c>，
/// 业务表中的历史值保留但不再展示；已删除字段的编码在本对象内不复用，旧值因此永远不会被按新类型解读。
/// </remarks>
[Audited("kernel.field_definition", Category = "config", LabelProperty = "Code")]
internal sealed class FieldDefinition : ITenantOwned, IVersioned
{
    public const string StatusActive = "active";
    public const string StatusDeleted = "deleted";

    private FieldDefinition()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>业务对象代码，如 <c>basedata.material</c>。</summary>
    public string BusinessObjectCode { get; private set; } = "";

    /// <summary>字段编码，创建后不可改；字段键为 <c>ext.{编码}</c>。</summary>
    public string Code { get; private set; } = "";

    /// <summary>字段类型，创建后不可改。</summary>
    public FieldType Type { get; private set; }

    /// <summary>字段名称（租户录入，不走资源键）。</summary>
    public string Name { get; private set; } = "";

    public string? Help { get; private set; }

    public bool IsRequired { get; private set; }

    public bool IsFilterable { get; private set; }

    public bool IsListVisible { get; private set; }

    public bool IsExportable { get; private set; }

    public IReadOnlyList<FieldOption>? Options { get; private set; }

    /// <summary>引用字段指向的业务对象代码（BE-110），仅 <c>reference</c>；与类型一样创建后不可改。</summary>
    public string? ReferenceObject { get; private set; }

    public int? Scale { get; private set; }

    public FieldRules? Rules { get; private set; }

    /// <summary>附件配置（BE-110），仅 <c>attachment</c>；省略的项用附件对象的默认值。</summary>
    public AttachmentOptions? Attachment { get; private set; }

    /// <summary><c>active</c> / <c>deleted</c>。</summary>
    public string Status { get; private set; } = StatusActive;

    public DateTimeOffset? DeletedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，由内核数据层映射，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    public bool IsDeleted => Status == StatusDeleted;

    public string Key => CustomFields.KeyOf(Code);

    public static Result<FieldDefinition> Create(
        string businessObjectCode, string? code, FieldType? type, string? referenceObject, Func<string, bool> isKnownTarget,
        CustomFieldSpec spec, DateTimeOffset now, Guid userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(businessObjectCode);
        ArgumentNullException.ThrowIfNull(spec);

        var errors = new List<FieldError>();
        errors.AddRange(CustomFieldValidator.ValidateCode(code));
        errors.AddRange(CustomFieldValidator.ValidateType(type));
        if (type is { } validType && FieldTypes.CustomSupported.Contains(validType))
        {
            errors.AddRange(CustomFieldValidator.ValidateReference(validType, referenceObject, isKnownTarget));
            errors.AddRange(CustomFieldValidator.ValidateSpec(validType, spec));
        }

        if (errors.ToValidationError() is { } error)
        {
            return error;
        }

        var field = new FieldDefinition
        {
            Id = Guid.CreateVersion7(),
            BusinessObjectCode = businessObjectCode,
            Code = code!, // 上面已校验非空
            Type = type!.Value, // 上面已校验非空
            ReferenceObject = type == FieldType.Reference ? referenceObject : null,
            CreatedAt = now,
            CreatedBy = userId,
        };
        field.Apply(spec, now, userId);
        return field;
    }

    /// <summary>修改可变属性。<paramref name="type"/> 给出且与原类型不同时拒绝（F-K01 规则 2）。</summary>
    public Result Update(FieldType? type, CustomFieldSpec spec, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(spec);

        if (type is { } requested && requested != Type)
        {
            return MetadataErrors.TypeImmutable;
        }

        if (CustomFieldValidator.ValidateSpec(Type, spec).ToValidationError() is { } error)
        {
            return error;
        }

        // 选项只能停用不能删除：已有数据里的选项值必须仍能显示（契约 §3.4 disabled）
        if (Options is not null)
        {
            var kept = (spec.Options ?? []).Select(option => option.Value).ToHashSet(StringComparer.Ordinal);
            if (Options.FirstOrDefault(option => !kept.Contains(option.Value)) is { } removed)
            {
                return new AppError(
                    MetadataErrors.OptionUndeletable,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["option"] = removed.Label ?? removed.Value });
            }
        }

        Apply(spec, now, userId);
        return Result.Ok();
    }

    /// <summary>删除：标记为已删除，历史值保留在业务表中但不再展示（F-K01 规则 2）。</summary>
    public void Delete(DateTimeOffset now, Guid userId)
    {
        Status = StatusDeleted;
        DeletedAt = now;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    public ObjectField ToObjectField(ReferenceOptions? reference = null) => new()
    {
        Reference = reference,
        Key = Key,
        Source = FieldSource.Custom,
        Type = Type,
        Label = Name,
        Help = Help,
        Options = Options,
        Scale = Scale,
        Rules = Rules,
        Attachment = Attachment,
        Required = IsRequired,
        Filterable = IsFilterable,
        ListVisible = IsListVisible,
        Exportable = IsExportable,
    };

    private void Apply(CustomFieldSpec spec, DateTimeOffset now, Guid userId)
    {
        Name = spec.Name!.Trim(); // ValidateSpec 已保证非空
        Help = string.IsNullOrWhiteSpace(spec.Help) ? null : spec.Help.Trim();
        IsRequired = spec.Required;
        IsFilterable = spec.Filterable;
        IsListVisible = spec.ListVisible;
        IsExportable = spec.Exportable;
        Options = spec.Options is null
            ? null
            : [.. spec.Options.Select(option => new FieldOption
            {
                Value = option.Value,
                Label = option.Label!.Trim(), // ValidateSpec 已保证非空
                Disabled = option.Disabled == true ? true : null,
            })];
        Scale = spec.Scale;
        Rules = spec.Rules is { MinLength: null, MaxLength: null, Min: null, Max: null, Pattern: null } ? null : spec.Rules;
        Attachment = spec.Attachment is null ? null : Normalize(spec.Attachment);
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>扩展名去重（已由校验保证为小写带点）；全空的配置不存。</summary>
    private static AttachmentOptions? Normalize(AttachmentOptions options)
    {
        var accept = options.Accept is { Count: > 0 } list ? (IReadOnlyList<string>)[.. list.Distinct(StringComparer.Ordinal)] : null;
        return options.MaxCount is null && options.MaxSizeMb is null && accept is null
            ? null
            : new AttachmentOptions { MaxCount = options.MaxCount, MaxSizeMb = options.MaxSizeMb, Accept = accept };
    }
}
