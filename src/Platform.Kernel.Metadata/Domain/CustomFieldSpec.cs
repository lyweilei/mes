using System.Globalization;
using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.Domain;

/// <summary>自定义字段可修改的属性（F-K01「字段属性」中除编码、类型以外的部分）。</summary>
internal sealed record CustomFieldSpec
{
    public string? Name { get; init; }

    public string? Help { get; init; }

    public bool Required { get; init; }

    public bool Filterable { get; init; }

    public bool ListVisible { get; init; } = true;

    public bool Exportable { get; init; } = true;

    public IReadOnlyList<FieldOption>? Options { get; init; }

    public int? Scale { get; init; }

    public FieldRules? Rules { get; init; }

    /// <summary>附件配置（BE-110），仅 <c>attachment</c> 类型。</summary>
    public AttachmentOptions? Attachment { get; init; }
}

/// <summary>
/// 自定义字段定义的校验（F-K01）。产出的定义必须能被契约检查器接受（契约 §3.4、§4.3）：
/// 编码格式、名称长度、选项只出现在选择类型上、规则只出现在适用类型上、边界值格式与大小关系、正则可编译。
/// </summary>
internal static partial class CustomFieldValidator
{
    public const int MaxNameLength = 50;
    public const int MaxHelpLength = 200;
    public const int MaxOptions = 200;
    public const int MaxTextLength = 10000;
    public const int MaxPatternLength = 500;
    public const int MaxAttachmentCount = 20;
    public const int MaxAttachmentSizeMb = 200;
    public const int MaxAcceptCount = 50;

    public static IReadOnlyList<FieldError> ValidateCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return [FieldError.Validation("code", "validation.required")];
        }

        return CodePattern().IsMatch(code) ? [] : [FieldError.Validation("code", "validation.pattern")];
    }

    public static IReadOnlyList<FieldError> ValidateType(FieldType? type) =>
        type switch
        {
            null => [FieldError.Validation("type", "validation.required")],
            { } value when !FieldTypes.CustomSupported.Contains(value) => [FieldError.Validation("type", "validation.option_invalid")],
            _ => [],
        };

    /// <summary>引用字段必须指向已声明的引用目标；其他类型不得带引用对象（BE-110）。</summary>
    public static IReadOnlyList<FieldError> ValidateReference(FieldType type, string? referenceObject, Func<string, bool> isKnownTarget)
    {
        ArgumentNullException.ThrowIfNull(isKnownTarget);

        if (type != FieldType.Reference)
        {
            return referenceObject is null ? [] : [FieldError.FromCode("referenceObject", CommonErrors.RequestInvalid)];
        }

        if (string.IsNullOrWhiteSpace(referenceObject))
        {
            return [FieldError.Validation("referenceObject", "validation.required")];
        }

        return isKnownTarget(referenceObject) ? [] : [FieldError.Validation("referenceObject", "validation.option_invalid")];
    }

    public static IReadOnlyList<FieldError> ValidateSpec(FieldType type, CustomFieldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var errors = new List<FieldError>();
        CheckText(errors, "name", spec.Name, required: true, MaxNameLength);
        CheckText(errors, "help", spec.Help, required: false, MaxHelpLength);
        CheckOptions(errors, type, spec.Options);
        CheckScale(errors, type, spec.Scale);
        CheckRules(errors, type, spec.Scale, spec.Rules);
        CheckAttachment(errors, type, spec.Attachment);
        return errors;
    }

    /// <summary>按 Unicode 码点计数（契约 §4.3，与前端一致）。</summary>
    public static int CodePoints(string value) => value.EnumerateRunes().Count();

    private static void CheckText(List<FieldError> errors, string field, string? value, bool required, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add(FieldError.Validation(field, "validation.required"));
            }

            return;
        }

        if (CodePoints(value) > maxLength)
        {
            errors.Add(FieldError.Validation(field, "validation.max_length", Args("max", maxLength)));
        }
    }

    private static void CheckOptions(List<FieldError> errors, FieldType type, IReadOnlyList<FieldOption>? options)
    {
        if (!FieldTypes.HasOptions(type))
        {
            if (options is not null)
            {
                errors.Add(FieldError.FromCode("options", CommonErrors.RequestInvalid));
            }

            return;
        }

        if (options is null || options.Count == 0)
        {
            errors.Add(FieldError.Validation("options", "validation.required"));
            return;
        }

        if (options.Count > MaxOptions)
        {
            errors.Add(FieldError.Validation("options", "validation.max", Args("max", MaxOptions.ToString(CultureInfo.InvariantCulture))));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < options.Count; index++)
        {
            var option = options[index];
            var path = $"options[{index}]";
            if (option is null)
            {
                errors.Add(FieldError.Validation(path, "validation.required"));
                continue;
            }

            if (string.IsNullOrEmpty(option.Value) || !OptionValuePattern().IsMatch(option.Value))
            {
                errors.Add(FieldError.Validation($"{path}.value", "validation.pattern"));
            }
            else if (!seen.Add(option.Value))
            {
                errors.Add(FieldError.FromCode($"{path}.value", CommonErrors.CodeDuplicated, Args("code", option.Value)));
            }

            // 租户选项的名称是录入的文本，不用资源键（docs/standards/05 §1）
            if (option.LabelKey is not null)
            {
                errors.Add(FieldError.FromCode($"{path}.labelKey", CommonErrors.RequestInvalid));
            }

            CheckText(errors, $"{path}.label", option.Label, required: true, MaxNameLength);
        }
    }

    /// <summary>附件配置只出现在附件字段上；省略的项用附件对象的默认值（文件数 ≤ 20、扩展名与大小随对象）。</summary>
    private static void CheckAttachment(List<FieldError> errors, FieldType type, AttachmentOptions? attachment)
    {
        if (attachment is null)
        {
            return;
        }

        if (!type.IsAttachmentKind())
        {
            errors.Add(FieldError.FromCode("attachment", CommonErrors.RequestInvalid));
            return;
        }

        if (attachment.MaxCount is { } count && (count < 1 || count > MaxAttachmentCount))
        {
            errors.Add(FieldError.Validation(
                "attachment.maxCount",
                count < 1 ? "validation.min" : "validation.max",
                count < 1 ? Args("min", "1") : Args("max", MaxAttachmentCount)));
        }

        if (attachment.MaxSizeMb is { } size && (size < 1 || size > MaxAttachmentSizeMb))
        {
            errors.Add(FieldError.Validation(
                "attachment.maxSizeMb",
                size < 1 ? "validation.min" : "validation.max",
                size < 1 ? Args("min", "1") : Args("max", MaxAttachmentSizeMb)));
        }

        if (attachment.Accept is { } accept)
        {
            if (accept.Count == 0 || accept.Count > MaxAcceptCount)
            {
                errors.Add(FieldError.Validation("attachment.accept", accept.Count == 0 ? "validation.required" : "validation.max", Args("max", MaxAcceptCount)));
            }

            for (var index = 0; index < accept.Count; index++)
            {
                if (accept[index] is not { } extension || !AcceptPattern().IsMatch(extension))
                {
                    errors.Add(FieldError.Validation($"attachment.accept[{index}]", "validation.pattern"));
                }
                else if (type == FieldType.Image && !Platform.Kernel.Forms.AttachmentFieldValues.ImageExtensions.Contains(extension.ToLowerInvariant(), StringComparer.Ordinal))
                {
                    errors.Add(FieldError.Validation($"attachment.accept[{index}]", "validation.attachment_type"));
                }
            }
        }
    }

    private static void CheckScale(List<FieldError> errors, FieldType type, int? scale)
    {
        if (scale is null)
        {
            return;
        }

        if (!type.IsDecimalKind())
        {
            errors.Add(FieldError.FromCode("scale", CommonErrors.RequestInvalid));
        }
        else if (scale < 0)
        {
            errors.Add(FieldError.Validation("scale", "validation.min", Args("min", "0")));
        }
        else if (scale > 6)
        {
            errors.Add(FieldError.Validation("scale", "validation.max", Args("max", "6")));
        }
    }

    private static void CheckRules(List<FieldError> errors, FieldType type, int? scale, FieldRules? rules)
    {
        if (rules is null)
        {
            return;
        }

        if (rules.MinLength is not null || rules.MaxLength is not null)
        {
            if (!FieldTypes.HasLength(type))
            {
                errors.Add(FieldError.FromCode("rules", CommonErrors.RequestInvalid));
            }
            else
            {
                CheckLength(errors, "rules.minLength", rules.MinLength);
                CheckLength(errors, "rules.maxLength", rules.MaxLength);
                if (rules.MinLength is { } min && rules.MaxLength is { } max && min > max)
                {
                    errors.Add(FieldError.Validation("rules.minLength", "validation.max", Args("max", max.ToString(CultureInfo.InvariantCulture))));
                }
            }
        }

        if (rules.Min is not null || rules.Max is not null)
        {
            if (!FieldTypes.HasRange(type))
            {
                errors.Add(FieldError.FromCode("rules", CommonErrors.RequestInvalid));
            }
            else
            {
                var min = ParseBound(errors, "rules.min", rules.Min, type, scale);
                var max = ParseBound(errors, "rules.max", rules.Max, type, scale);
                if (min is not null && max is not null && min > max)
                {
                    errors.Add(FieldError.Validation("rules.min", "validation.max", Args("max", rules.Max)));
                }
            }
        }

        if (rules.Pattern is not null)
        {
            if (type != FieldType.Text)
            {
                errors.Add(FieldError.FromCode("rules", CommonErrors.RequestInvalid));
            }
            else if (rules.Pattern.Length == 0 || rules.Pattern.Length > MaxPatternLength || !IsValidPattern(rules.Pattern))
            {
                errors.Add(FieldError.Validation("rules.pattern", "validation.pattern"));
            }
        }
    }

    private static void CheckLength(List<FieldError> errors, string field, int? value)
    {
        if (value is < 0)
        {
            errors.Add(FieldError.Validation(field, "validation.min", Args("min", "0")));
        }
        else if (value > MaxTextLength)
        {
            errors.Add(FieldError.Validation(field, "validation.max", Args("max", MaxTextLength.ToString(CultureInfo.InvariantCulture))));
        }
    }

    /// <summary>边界值为十进制字符串（契约 §4.3、ADR 0004 #4）：整数字段必须是整数，小数字段符合 numeric(18,6) 与小数位数。</summary>
    private static decimal? ParseBound(List<FieldError> errors, string field, string? value, FieldType type, int? scale)
    {
        if (value is null)
        {
            return null;
        }

        var valid = type == FieldType.Integer
            ? IntegerPattern().IsMatch(value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                && Math.Abs(integer) <= 9007199254740991L
            : DecimalPattern().IsMatch(value) && DecimalPlaces(value) <= (scale ?? 6);

        if (!valid)
        {
            errors.Add(FieldError.Validation(field, type == FieldType.Integer ? "validation.integer" : "validation.decimal"));
            return null;
        }

        return decimal.Parse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    private static int DecimalPlaces(string value)
    {
        var point = value.IndexOf('.', StringComparison.Ordinal);
        return point < 0 ? 0 : value.Length - point - 1;
    }

    /// <summary>契约 §4.3：ECMAScript 语法、整串匹配。这里只确认能编译。</summary>
    private static bool IsValidPattern(string pattern)
    {
        try
        {
            _ = new Regex($"^(?:{pattern})$", RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(100));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static Dictionary<string, object?> Args(string name, object? value) => new(StringComparer.Ordinal) { [name] = value };

    /// <summary>自定义字段编码（契约 §3.2）。</summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex CodePattern();

    /// <summary>租户选项值：小写字母数字下划线。</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_]{0,39}$")]
    private static partial Regex OptionValuePattern();

    /// <summary>扩展名：小写、带点（如 <c>.pdf</c>）。</summary>
    [GeneratedRegex(@"^\.[a-z0-9]{1,10}$")]
    private static partial Regex AcceptPattern();

    [GeneratedRegex(@"^-?\d{1,16}$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^-?\d{1,12}(\.\d{1,6})?$")]
    private static partial Regex DecimalPattern();
}

/// <summary>把字段错误收集成一次校验失败（04 §6）。</summary>
internal static class FieldErrorExtensions
{
    public static AppError? ToValidationError(this IReadOnlyList<FieldError> errors) =>
        errors.Count == 0 ? null : AppError.Validation(errors);
}
