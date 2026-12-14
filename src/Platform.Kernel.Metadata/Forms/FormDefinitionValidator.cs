using System.Text.Json;
using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.Forms;

/// <summary>
/// 表单设计的内容校验（BE-111）：纯函数。字段只能引用字段清单里的字段，布局取值落在契约允许的范围内，
/// 必填字段被隐藏时必须给默认值（否则用户无从填写、保存必失败），默认值按字段规则校验。
/// 角色是否存在、名称是否重复、角色是否已属于别的表单需要查库，由 <see cref="FormDefinitionService"/> 判定。
/// </summary>
internal static partial class FormDefinitionValidator
{
    public const int MaxGroups = 20;
    public const int MaxFieldsPerForm = 200;
    public const int MaxRoles = 50;
    public const int MaxDetails = 10;
    public const int MaxColumnsPerDetail = 100;
    public const int GroupTitleMaxLength = 50;

    /// <summary>校验，返回全部字段错误；通过时为空。</summary>
    public static IReadOnlyList<FieldError> Validate(SaveFormDefinitionRequest request, ObjectFieldSet fieldSet)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(fieldSet);

        var errors = new List<FieldError>();
        CheckName(errors, request.Name);
        CheckColumns(errors, "columns", request.Columns);
        if (request.RoleIds is { Count: > MaxRoles })
        {
            errors.Add(FieldError.Validation("roleIds", "validation.max", Args("max", MaxRoles)));
        }

        CheckGroups(errors, request, fieldSet);
        CheckDetails(errors, request.Details);
        return errors;
    }

    /// <summary>
    /// 子表设计的结构校验：子表键、列键格式与不重复，列宽 ≥ 1。子表与列是否存在取决于业务对象的声明（渲染时忽略已不存在的），这里不判定；
    /// 隐藏的必填列需要默认值、默认值按列规则校验，由子表声明可用时的校验补充（见 ADR 0058）。
    /// </summary>
    private static void CheckDetails(List<FieldError> errors, IReadOnlyList<FormLayoutDetail>? details)
    {
        if (details is null)
        {
            return;
        }

        if (details.Count > MaxDetails)
        {
            errors.Add(FieldError.Validation("details", "validation.max", Args("max", MaxDetails)));
            return;
        }

        var detailKeys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < details.Count; index++)
        {
            var detail = details[index];
            var path = $"details[{index}]";
            if (detail is null || string.IsNullOrEmpty(detail.Key) || !DetailKeyPattern().IsMatch(detail.Key))
            {
                errors.Add(FieldError.Validation(path + ".key", "validation.pattern"));
                continue;
            }

            if (!detailKeys.Add(detail.Key))
            {
                errors.Add(FieldError.Validation(path + ".key", "validation.option_invalid"));
            }

            if (detail.Columns is null || detail.Columns.Count > MaxColumnsPerDetail)
            {
                errors.Add(FieldError.Validation(path + ".columns", detail.Columns is null ? "validation.required" : "validation.max", detail.Columns is null ? null : Args("max", MaxColumnsPerDetail)));
                continue;
            }

            var columnKeys = new HashSet<string>(StringComparer.Ordinal);
            for (var position = 0; position < detail.Columns.Count; position++)
            {
                var column = detail.Columns[position];
                var columnPath = $"{path}.columns[{position}]";
                if (column is null || string.IsNullOrEmpty(column.Key) || !columnKeys.Add(column.Key))
                {
                    errors.Add(FieldError.Validation(columnPath + ".key", "validation.option_invalid"));
                    continue;
                }

                if (column.Width is < 1)
                {
                    errors.Add(FieldError.Validation(columnPath + ".width", "validation.min", Args("min", 1)));
                }
            }
        }
    }

    private static void CheckName(List<FieldError> errors, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (CustomFieldValidator.CodePoints(name.Trim()) > FormDefinition.NameMaxLength)
        {
            errors.Add(FieldError.Validation("name", "validation.max_length", Args("max", FormDefinition.NameMaxLength)));
        }
    }

    private static bool CheckColumns(List<FieldError> errors, string path, int? columns)
    {
        if (columns is null)
        {
            errors.Add(FieldError.Validation(path, "validation.required"));
            return false;
        }

        if (columns < 1)
        {
            errors.Add(FieldError.Validation(path, "validation.min", Args("min", 1)));
            return false;
        }

        if (columns > 4)
        {
            errors.Add(FieldError.Validation(path, "validation.max", Args("max", 4)));
            return false;
        }

        return true;
    }

    private static void CheckGroups(List<FieldError> errors, SaveFormDefinitionRequest request, ObjectFieldSet fieldSet)
    {
        var groups = request.Groups;
        if (groups is null || groups.Count == 0)
        {
            errors.Add(FieldError.Validation("groups", "validation.required"));
            return;
        }

        if (groups.Count > MaxGroups)
        {
            errors.Add(FieldError.Validation("groups", "validation.max", Args("max", MaxGroups)));
            return;
        }

        // 默认值按「新建」表单里该字段的样子校验（选项、类型、规则）；必填只在隐藏时另行要求，所以这里去掉必填
        var createSchema = FormSchemaBuilder.Build(fieldSet, FormMode.Create).Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var formColumns = request.Columns is >= 1 and <= 4 ? request.Columns.Value : 4; // 列数本身有误时已单独报错，跨列不再重复报
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            var path = $"groups[{index}]";
            if (group is null)
            {
                errors.Add(FieldError.Validation(path, "validation.required"));
                continue;
            }

            if (string.IsNullOrEmpty(group.Code) || !GroupCodePattern().IsMatch(group.Code))
            {
                errors.Add(FieldError.Validation(path + ".code", "validation.pattern"));
            }
            else if (!codes.Add(group.Code))
            {
                errors.Add(FieldError.Validation(path + ".code", "validation.option_invalid"));
            }

            if (string.IsNullOrWhiteSpace(group.Title))
            {
                errors.Add(FieldError.Validation(path + ".title", "validation.required"));
            }
            else if (CustomFieldValidator.CodePoints(group.Title.Trim()) > GroupTitleMaxLength)
            {
                errors.Add(FieldError.Validation(path + ".title", "validation.max_length", Args("max", GroupTitleMaxLength)));
            }

            var groupColumns = formColumns;
            if (group.Columns is { } own && CheckColumns(errors, path + ".columns", own))
            {
                groupColumns = own;
            }

            if (group.Fields is null || group.Fields.Count == 0)
            {
                errors.Add(FieldError.Validation(path + ".fields", "validation.required"));
                continue;
            }

            for (var position = 0; position < group.Fields.Count; position++)
            {
                total++;
                CheckField(errors, $"{path}.fields[{position}]", group.Fields[position], groupColumns, keys, createSchema);
            }
        }

        if (total > MaxFieldsPerForm)
        {
            errors.Add(FieldError.Validation("groups", "validation.max", Args("max", MaxFieldsPerForm)));
        }
    }

    private static void CheckField(
        List<FieldError> errors, string path, FormLayoutField? item, int groupColumns, HashSet<string> keys,
        Dictionary<string, FormFieldSchema> schema)
    {
        if (item is null || !schema.TryGetValue(item.Key, out var field) || !keys.Add(item.Key))
        {
            errors.Add(FieldError.Validation(path + ".key", "validation.option_invalid"));
            return;
        }

        if (item.Span is { } span && (span < 1 || span > groupColumns))
        {
            errors.Add(FieldError.Validation(path + ".span", span < 1 ? "validation.min" : "validation.max", Args(span < 1 ? "min" : "max", span < 1 ? 1 : groupColumns)));
        }

        var hasDefault = item.DefaultValue is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) };
        if (hasDefault)
        {
            if (field.Type == FieldType.Formula)
            {
                errors.Add(FieldError.Validation(path + ".defaultValue", "validation.option_invalid"));
            }
            else if (FormValueValidator.ValidateField(field with { Required = null }, item.DefaultValue) is { } invalid)
            {
                errors.Add(invalid with { Field = path + ".defaultValue" });
            }
            else if (FormValueValidator.ValidateField(field with { Required = true }, item.DefaultValue) is { } blank)
            {
                // 只含空白、空数组之类：按「未填」处理的值不算默认值
                errors.Add(blank with { Field = path + ".defaultValue" });
            }
        }

        // 必填字段隐藏后用户填不了，必须有默认值兜底
        if (item.Hidden == true && field.Required == true && !hasDefault)
        {
            errors.Add(FieldError.Validation(path + ".defaultValue", "validation.required"));
        }
    }

    private static Dictionary<string, object?> Args(string name, object? value) => new(StringComparer.Ordinal) { [name] = value };

    [GeneratedRegex("^[a-z][A-Za-z0-9]{0,29}$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex DetailKeyPattern();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,29}$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex GroupCodePattern();
}
