using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.Kernel.Schemas;

/// <summary>
/// Schema 契约的结构性检查（契约 §9）。前端 <c>packages/shared</c> 的 <c>checkFormSchema</c> /
/// <c>checkListSchema</c> / <c>checkListQuery</c> 实现同一组约束，两端对同一份样例给出相同结论。
/// 返回问题列表，空列表表示通过；每条格式为 <c>路径: 问题</c>，只给开发看。
/// </summary>
/// <remarks>
/// 用途：BE-009 / BE-010 在测试中检查产出的 Schema；BE-010 用 <see cref="CheckListQuery"/> 做筛选字段白名单校验。
/// 它不做字段值的业务校验（必填、长度等），那是表单保存时的事。
/// </remarks>
public static partial class SchemaChecker
{
    private const long MaxSafeInteger = 9007199254740991;

    /// <summary>检查表单 Schema。</summary>
    public static IReadOnlyList<string> CheckFormSchema(FormSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        var problems = new List<string>();

        CheckHeader(problems, schema.SchemaVersion, schema.ObjectCode, schema.Revision);
        CheckCode(problems, "formCode", schema.FormCode, ObjectCodePattern());
        CheckColumns(problems, "columns", schema.Columns);

        var fields = CheckFormFields(problems, "fields", schema.Fields);

        var placed = new HashSet<string>(StringComparer.Ordinal);
        var groupCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in schema.Groups)
        {
            var path = $"groups[{group.Code}]";
            CheckCode(problems, path + ".code", group.Code, SnakeCodePattern());
            if (!groupCodes.Add(group.Code))
            {
                problems.Add($"{path}: duplicate group code");
            }

            CheckText(problems, path, group.TitleKey, group.Title, "title");
            if (group.Columns is { } columns)
            {
                CheckColumns(problems, path + ".columns", columns);
            }

            var effectiveColumns = group.Columns ?? schema.Columns;
            foreach (var key in group.Fields)
            {
                if (!fields.TryGetValue(key, out var field))
                {
                    problems.Add($"{path}: unknown field '{key}'");
                    continue;
                }

                if (!placed.Add(key))
                {
                    problems.Add($"{path}: field '{key}' is placed in more than one group");
                }

                if (field.Span is { } span && span > effectiveColumns)
                {
                    problems.Add($"fields[{key}].span: {span} exceeds group columns {effectiveColumns}");
                }
            }
        }

        foreach (var key in fields.Keys.Where(key => !placed.Contains(key)))
        {
            problems.Add($"fields[{key}]: not placed in any group");
        }

        foreach (var field in schema.Fields)
        {
            CheckFieldPaths(problems, $"fields[{field.Key}]", field, fields, rowFields: null);
        }

        var detailKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var detail in schema.Details ?? [])
        {
            var path = $"details[{detail.Key}]";
            CheckCode(problems, path + ".key", detail.Key, SystemKeyPattern());
            if (!detailKeys.Add(detail.Key) || fields.ContainsKey(detail.Key))
            {
                problems.Add($"{path}: duplicate key");
            }

            CheckCode(problems, path + ".objectCode", detail.ObjectCode, ObjectCodePattern());
            CheckText(problems, path, detail.TitleKey, detail.Title, "title");
            var columns = CheckFormFields(problems, path + ".fields", detail.Fields);
            CheckPicker(problems, path, detail);
            if (detail.MinRows < 0 || detail.MaxRows < 1 || detail.MinRows > detail.MaxRows)
            {
                problems.Add($"{path}: invalid minRows / maxRows");
            }

            foreach (var column in detail.Fields)
            {
                CheckFieldPaths(problems, $"{path}.fields[{column.Key}]", column, fields, columns);
            }
        }

        return problems;
    }

    /// <summary>选择器子表（契约 §4.4，1.2）：<c>pickerColumn</c> 只用于 <c>picker</c>，必填且指向本子表的引用列，子表只能有这一列。</summary>
    private static void CheckPicker(List<string> problems, string path, FormDetail detail)
    {
        if (detail.Layout != DetailLayout.Picker)
        {
            if (detail.PickerColumn is not null)
            {
                problems.Add($"{path}: pickerColumn is only allowed with layout 'picker'");
            }

            return;
        }

        if (detail.PickerColumn is null)
        {
            problems.Add($"{path}: layout 'picker' requires pickerColumn");
            return;
        }

        var column = detail.Fields.FirstOrDefault(field => field.Key == detail.PickerColumn);
        if (column is null)
        {
            problems.Add($"{path}: pickerColumn '{detail.PickerColumn}' is not a column of this detail");
        }
        else if (column.Type != FieldType.Reference)
        {
            problems.Add($"{path}: pickerColumn '{detail.PickerColumn}' must be a reference column");
        }

        if (detail.Fields.Count != 1)
        {
            problems.Add($"{path}: a picker detail must have exactly one column (the pickerColumn)");
        }
    }

    /// <summary>检查列表 Schema。</summary>
    public static IReadOnlyList<string> CheckListSchema(ListSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        var problems = new List<string>();

        CheckHeader(problems, schema.SchemaVersion, schema.ObjectCode, schema.Revision);
        CheckCode(problems, "listCode", schema.ListCode, ObjectCodePattern());

        var fields = new Dictionary<string, ListFieldSchema>(StringComparer.Ordinal);
        foreach (var field in schema.Fields)
        {
            var path = $"fields[{field.Key}]";
            if (!fields.TryAdd(field.Key, field))
            {
                problems.Add($"{path}: duplicate key");
            }

            CheckFieldBase(problems, path, field);

            if (field.Sortable == true && !FilterOperatorMatrix.IsSortable(field.EffectiveType))
            {
                problems.Add($"{path}: type '{Name(field.Type)}' cannot be sortable");
            }

            var operators = field.Operators ?? [];
            if (field.Filterable == true && operators.Count == 0)
            {
                problems.Add($"{path}: filterable field requires operators");
            }

            if (field.Filterable != true && operators.Count > 0)
            {
                problems.Add($"{path}: operators given but field is not filterable");
            }

            if (operators.Distinct().Count() != operators.Count)
            {
                problems.Add($"{path}: duplicate operators");
            }

            var allowed = FilterOperatorMatrix.For(field);
            foreach (var op in operators.Where(op => !allowed.Contains(op)))
            {
                problems.Add($"{path}: operator '{Name(op)}' is not allowed for type '{Name(field.EffectiveType)}'");
            }
        }

        var columnKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in schema.Columns)
        {
            var path = $"columns[{column.Key}]";
            if (!fields.ContainsKey(column.Key))
            {
                problems.Add($"{path}: unknown field");
            }

            if (!columnKeys.Add(column.Key))
            {
                problems.Add($"{path}: duplicate column");
            }

            if (column.Width is <= 0)
            {
                problems.Add($"{path}.width: must be positive");
            }
        }

        CheckSort(problems, "defaultSort", schema.DefaultSort, fields);

        if (schema.PageSizes.Count == 0 || schema.PageSizes.Any(size => size is < 1 or > SchemaContract.MaxPageSize))
        {
            problems.Add($"pageSizes: must be non-empty and within 1..{SchemaContract.MaxPageSize}");
        }

        if (!schema.PageSizes.Contains(schema.DefaultPageSize))
        {
            problems.Add("defaultPageSize: must be one of pageSizes");
        }

        if (schema.Export.SyncMaxRows < 1)
        {
            problems.Add("export.syncMaxRows: must be positive");
        }

        return problems;
    }

    /// <summary>
    /// 按列表 Schema 检查查询请求：筛选字段白名单、运算符、值的形式、排序字段、分页范围（契约 §7）。
    /// 先确保 Schema 本身通过 <see cref="CheckListSchema"/>。
    /// </summary>
    public static IReadOnlyList<string> CheckListQuery(ListSchema schema, ListQueryRequest request)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(request);
        var problems = new List<string>();
        var fields = ToLookup(schema);

        CheckFilters(problems, request.Filters, fields);
        CheckSort(problems, "sort", request.Sort, fields);

        if (request.Page is < 1)
        {
            problems.Add("page: must be >= 1");
        }

        if (request.PageSize is < 1 or > SchemaContract.MaxPageSize)
        {
            problems.Add($"pageSize: must be within 1..{SchemaContract.MaxPageSize}");
        }

        return problems;
    }

    /// <summary>按列表 Schema 检查导出请求（契约 §7.5）。</summary>
    public static IReadOnlyList<string> CheckExport(ListSchema schema, ExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(request);
        var problems = new List<string>();
        var fields = ToLookup(schema);

        if (!schema.Export.Enabled)
        {
            problems.Add("export: not enabled");
        }

        CheckFilters(problems, request.Filters, fields);
        CheckSort(problems, "sort", request.Sort, fields);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in request.Columns ?? [])
        {
            if (!fields.TryGetValue(key, out var field))
            {
                problems.Add($"columns[{key}]: unknown field");
            }
            else if (field.Exportable == false)
            {
                problems.Add($"columns[{key}]: field is not exportable");
            }

            if (!seen.Add(key))
            {
                problems.Add($"columns[{key}]: duplicate column");
            }
        }

        return problems;
    }

    private static Dictionary<string, ListFieldSchema> ToLookup(ListSchema schema) =>
        schema.Fields.DistinctBy(field => field.Key).ToDictionary(field => field.Key, StringComparer.Ordinal);

    private static void CheckHeader(List<string> problems, string schemaVersion, string objectCode, string revision)
    {
        if (!SchemaContract.IsSupported(schemaVersion))
        {
            problems.Add($"schemaVersion: '{schemaVersion}' is not supported (expected {SchemaContract.MajorVersion}.x)");
        }

        CheckCode(problems, "objectCode", objectCode, ObjectCodePattern());
        if (string.IsNullOrWhiteSpace(revision))
        {
            problems.Add("revision: must not be empty");
        }
    }

    private static Dictionary<string, FormFieldSchema> CheckFormFields(
        List<string> problems, string basePath, IReadOnlyList<FormFieldSchema> fields)
    {
        var result = new Dictionary<string, FormFieldSchema>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var path = $"{basePath}[{field.Key}]";
            if (!result.TryAdd(field.Key, field))
            {
                problems.Add($"{path}: duplicate key");
            }

            CheckFieldBase(problems, path, field);

            if (field.Span is < 1)
            {
                problems.Add($"{path}.span: must be >= 1");
            }

            if (field.Width is < 1)
            {
                problems.Add($"{path}.width: must be >= 1");
            }

            if (field.Type == FieldType.Formula && field.Required == true)
            {
                problems.Add($"{path}: formula field cannot be required");
            }

            if (field.DefaultValue is { } defaultValue && defaultValue.ValueKind != JsonValueKind.Null
                && (field.Type == FieldType.Formula || !IsValidValue(field, defaultValue)))
            {
                problems.Add($"{path}.defaultValue: does not match type '{Name(field.Type)}'");
            }

            if (field.Rules is { } rules)
            {
                CheckRules(problems, path + ".rules", field.Type, rules);
            }
        }

        return result;
    }

    private static void CheckFieldBase(List<string> problems, string path, FieldBase field)
    {
        var keyPattern = field.Source == FieldSource.Custom ? CustomKeyPattern() : SystemKeyPattern();
        if (!keyPattern.IsMatch(field.Key))
        {
            problems.Add($"{path}.key: invalid key for source '{Name(field.Source)}'");
        }

        CheckText(problems, path, field.LabelKey, field.Label, "label");

        var isChoice = field.Type is FieldType.Select or FieldType.MultiSelect;
        if (isChoice)
        {
            var options = field.Options ?? [];
            if (options.Count == 0)
            {
                problems.Add($"{path}.options: required for type '{Name(field.Type)}'");
            }

            if (options.DistinctBy(option => option.Value).Count() != options.Count)
            {
                problems.Add($"{path}.options: duplicate values");
            }

            foreach (var option in options)
            {
                CheckText(problems, $"{path}.options[{option.Value}]", option.LabelKey, option.Label, "label");
            }
        }
        else if (field.Options is not null)
        {
            problems.Add($"{path}.options: not allowed for type '{Name(field.Type)}'");
        }

        CheckPresence(problems, path, "reference", field.Reference is not null, field.Type is FieldType.Reference or FieldType.MultiReference, field.Type);
        CheckPresence(problems, path, "formula", field.Formula is not null, field.Type == FieldType.Formula, field.Type);
        if (field.Attachment is not null && !field.Type.IsAttachmentKind())
        {
            problems.Add($"{path}.attachment: not allowed for type '{Name(field.Type)}'");
        }

        if (field.Reference is { } reference)
        {
            CheckCode(problems, path + ".reference.objectCode", reference.ObjectCode, ObjectCodePattern());
            if (!reference.LookupUrl.StartsWith("/api/", StringComparison.Ordinal))
            {
                problems.Add($"{path}.reference.lookupUrl: must start with /api/");
            }
        }

        if (field.Formula is { } formula && formula.ResultType is not (FieldType.Text or FieldType.Integer
            or FieldType.Decimal or FieldType.Date or FieldType.DateTime or FieldType.Switch))
        {
            problems.Add($"{path}.formula.resultType: '{Name(formula.ResultType)}' is not allowed");
        }

        if (field.Scale is { } scale)
        {
            if (!field.EffectiveType.IsDecimalKind())
            {
                problems.Add($"{path}.scale: only allowed for decimal / money");
            }
            else if (scale is < 0 or > 6)
            {
                problems.Add($"{path}.scale: must be within 0..6");
            }
        }

        if (field.Quantity is { } quantity)
        {
            CheckQuantity(problems, path, field.Type, quantity);
        }
    }

    private static void CheckQuantity(List<string> problems, string path, FieldType type, QuantityOptions quantity)
    {
        if (type != FieldType.Decimal)
        {
            problems.Add($"{path}.quantity: only allowed for decimal");
        }

        var hasUnitFrom = quantity.UnitFrom is not null;
        var hasFixed = quantity.Scale is not null || quantity.RoundingRule is not null;
        if (hasUnitFrom == hasFixed || (hasFixed && (quantity.Scale is null || quantity.RoundingRule is null)))
        {
            problems.Add($"{path}.quantity: give either unitFrom, or both scale and roundingRule");
        }

        if (quantity.Scale is < 0 or > 6)
        {
            problems.Add($"{path}.quantity.scale: must be within 0..6");
        }

        if (quantity.RoundingRule is { } rule && rule is not ("half_up" or "up" or "down"))
        {
            problems.Add($"{path}.quantity.roundingRule: '{rule}' is not supported");
        }
    }

    /// <summary>
    /// 字段路径（契约 §3.5）：<c>fill</c> 的目标、<c>params</c> 与 <c>quantity.unitFrom</c> 的来源必须指向本表单中存在的字段；
    /// <c>row.</c> 前缀指同一行的列，只能用于子表列（<paramref name="rowFields"/> 非空）。
    /// </summary>
    private static void CheckFieldPaths(
        List<string> problems,
        string path,
        FormFieldSchema field,
        Dictionary<string, FormFieldSchema> headerFields,
        Dictionary<string, FormFieldSchema>? rowFields)
    {
        if (field.Reference?.Fill is { } fill)
        {
            foreach (var (target, attribute) in fill)
            {
                if (!SystemKeyPattern().IsMatch(attribute))
                {
                    problems.Add($"{path}.reference.fill: invalid attribute name '{attribute}'");
                }

                var resolved = ResolvePath(problems, path + ".reference.fill", target, headerFields, rowFields);
                if (resolved is not null && (ReferenceEquals(resolved, field) || resolved.Type == FieldType.Formula))
                {
                    problems.Add($"{path}.reference.fill: target '{target}' cannot be the field itself or a formula field");
                }
            }
        }

        if (field.Reference?.Params is { } parameters)
        {
            foreach (var (name, source) in parameters)
            {
                if (!SystemKeyPattern().IsMatch(name))
                {
                    problems.Add($"{path}.reference.params: invalid parameter name '{name}'");
                }

                ResolvePath(problems, path + ".reference.params", source, headerFields, rowFields);
            }
        }

        if (field.Quantity?.UnitFrom is { } unitFrom)
        {
            var resolved = ResolvePath(problems, path + ".quantity.unitFrom", unitFrom, headerFields, rowFields);
            if (resolved is not null && resolved.Type != FieldType.Reference)
            {
                problems.Add($"{path}.quantity.unitFrom: '{unitFrom}' is not a reference field");
            }
        }
    }

    private static FormFieldSchema? ResolvePath(
        List<string> problems,
        string path,
        string fieldPath,
        Dictionary<string, FormFieldSchema> headerFields,
        Dictionary<string, FormFieldSchema>? rowFields)
    {
        const string RowPrefix = "row.";
        FormFieldSchema? resolved;
        if (fieldPath.StartsWith(RowPrefix, StringComparison.Ordinal))
        {
            if (rowFields is null)
            {
                problems.Add($"{path}: 'row.' path '{fieldPath}' is only allowed in detail fields");
                return null;
            }

            rowFields.TryGetValue(fieldPath[RowPrefix.Length..], out resolved);
        }
        else
        {
            headerFields.TryGetValue(fieldPath, out resolved);
        }

        if (resolved is null)
        {
            problems.Add($"{path}: unknown field '{fieldPath}'");
        }

        return resolved;
    }

    private static void CheckRules(List<string> problems, string path, FieldType type, FieldRules rules)
    {
        var isText = type is FieldType.Text or FieldType.Textarea;
        var isNumber = type is FieldType.Integer or FieldType.Decimal or FieldType.Money;

        if ((rules.MinLength is not null || rules.MaxLength is not null) && !isText)
        {
            problems.Add($"{path}: minLength / maxLength only allowed for text / textarea");
        }

        if (rules.MinLength is < 0 || rules.MaxLength is < 1 || rules.MinLength > rules.MaxLength)
        {
            problems.Add($"{path}: invalid minLength / maxLength");
        }

        if ((rules.Min is not null || rules.Max is not null) && !isNumber)
        {
            problems.Add($"{path}: min / max only allowed for integer / decimal");
        }

        var boundPattern = type == FieldType.Integer ? IntegerStringPattern() : DecimalPattern();
        if (rules.Min is { } min && !boundPattern.IsMatch(min))
        {
            problems.Add($"{path}.min: '{min}' is not a valid {Name(type)}");
        }

        if (rules.Max is { } max && !boundPattern.IsMatch(max))
        {
            problems.Add($"{path}.max: '{max}' is not a valid {Name(type)}");
        }

        if (TryParseDecimal(rules.Min, out var minValue) && TryParseDecimal(rules.Max, out var maxValue) && minValue > maxValue)
        {
            problems.Add($"{path}: min is greater than max");
        }

        if (rules.Pattern is { } regex)
        {
            if (type != FieldType.Text)
            {
                problems.Add($"{path}.pattern: only allowed for text");
            }

            try
            {
                _ = new Regex($"^(?:{regex})$", RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException)
            {
                problems.Add($"{path}.pattern: not a valid ECMAScript regular expression");
            }
        }
    }

    private static void CheckFilters(
        List<string> problems, IReadOnlyList<FilterCondition>? filters, Dictionary<string, ListFieldSchema> fields)
    {
        var index = 0;
        foreach (var condition in filters ?? [])
        {
            var path = $"filters[{index++}]";
            if (!fields.TryGetValue(condition.Field, out var field) || field.Filterable != true)
            {
                problems.Add($"{path}: field '{condition.Field}' is not filterable");
                continue;
            }

            if (field.Operators is null || !field.Operators.Contains(condition.Operator))
            {
                problems.Add($"{path}: operator '{Name(condition.Operator)}' is not allowed for field '{condition.Field}'");
                continue;
            }

            if (!IsValidFilterValue(field, condition.Operator, condition.Value))
            {
                problems.Add($"{path}.value: invalid value for operator '{Name(condition.Operator)}'");
            }
        }
    }

    private static void CheckSort(
        List<string> problems, string basePath, IReadOnlyList<SortSpec>? sort, Dictionary<string, ListFieldSchema> fields)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spec in sort ?? [])
        {
            var path = $"{basePath}[{spec.Field}]";
            if (!fields.TryGetValue(spec.Field, out var field) || field.Sortable != true)
            {
                problems.Add($"{path}: field is not sortable");
            }

            if (!seen.Add(spec.Field))
            {
                problems.Add($"{path}: duplicate sort field");
            }
        }
    }

    private static bool IsValidFilterValue(FieldBase field, FilterOperator op, JsonElement? value)
    {
        var element = value ?? default;
        var kind = value is null ? JsonValueKind.Undefined : element.ValueKind;

        switch (op)
        {
            case FilterOperator.IsEmpty or FilterOperator.IsNotEmpty:
                return kind is JsonValueKind.Undefined or JsonValueKind.Null;
            case FilterOperator.In or FilterOperator.NotIn:
                return kind == JsonValueKind.Array
                    && element.GetArrayLength() is >= 1 and <= SchemaContract.MaxInValues
                    && element.EnumerateArray().All(item => IsValidScalar(field, item));
            case FilterOperator.Between:
                return kind == JsonValueKind.Array
                    && element.GetArrayLength() == 2
                    && element.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Null || IsValidScalar(field, item));
            default:
                return kind is not (JsonValueKind.Undefined or JsonValueKind.Null) && IsValidScalar(field, element);
        }
    }

    /// <summary>筛选里的「单值」：多选取一个选项值，其余同字段值（契约 §7.2）。</summary>
    private static bool IsValidScalar(FieldBase field, JsonElement value) => field.EffectiveType switch
    {
        FieldType.MultiSelect => IsOptionValue(field, value),
        FieldType.MultiReference => Guid.TryParseExact(StringOf(value), "D", out _),
        FieldType.Attachment or FieldType.Image => false,
        _ => IsValidValue(field, value),
    };

    /// <summary>字段值的 JSON 形式是否符合类型（契约 §3.1）。不检查必填、长度等规则。</summary>
    private static bool IsValidValue(FieldBase field, JsonElement value) => field.EffectiveType switch
    {
        FieldType.Text or FieldType.Textarea => value.ValueKind == JsonValueKind.String,
        FieldType.Integer => value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number) && Math.Abs(number) <= MaxSafeInteger,
        FieldType.Decimal or FieldType.Money => StringOf(value) is { } text && DecimalPattern().IsMatch(text),
        FieldType.Date => StringOf(value) is { } text && IsDate(text),
        FieldType.DateTime => StringOf(value) is { } text && IsDateTime(text),
        FieldType.Select => IsOptionValue(field, value),
        FieldType.MultiSelect => value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().All(item => IsOptionValue(field, item))
            && value.EnumerateArray().Select(item => item.GetString()).Distinct().Count() == value.GetArrayLength(),
        FieldType.Switch => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        FieldType.Reference => Guid.TryParseExact(StringOf(value), "D", out _),
        FieldType.MultiReference => value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().All(item => Guid.TryParseExact(StringOf(item), "D", out _))
            && value.EnumerateArray().Select(item => item.GetString()).Distinct(StringComparer.Ordinal).Count() == value.GetArrayLength(),
        FieldType.Attachment or FieldType.Image => value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().All(item => Guid.TryParseExact(StringOf(item), "D", out _)),
        _ => false,
    };

    private static bool IsOptionValue(FieldBase field, JsonElement value) =>
        StringOf(value) is { } text && (field.Options ?? []).Any(option => option.Value == text);

    private static bool IsDate(string value) =>
        DatePattern().IsMatch(value)
        && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static bool IsDateTime(string value) =>
        DateTimePattern().IsMatch(value)
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static bool TryParseDecimal(string? value, out decimal result) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);

    private static string? StringOf(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void CheckPresence(List<string> problems, string path, string name, bool present, bool expected, FieldType type)
    {
        if (expected && !present)
        {
            problems.Add($"{path}.{name}: required for type '{Name(type)}'");
        }
        else if (!expected && present)
        {
            problems.Add($"{path}.{name}: not allowed for type '{Name(type)}'");
        }
    }

    private static void CheckText(List<string> problems, string path, string? key, string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(text))
        {
            problems.Add($"{path}: {name}Key or {name} is required");
        }

        if (!string.IsNullOrWhiteSpace(key) && !ResourceKeyPattern().IsMatch(key))
        {
            problems.Add($"{path}.{name}Key: '{key}' is not a valid resource key");
        }
    }

    private static void CheckCode(List<string> problems, string path, string value, Regex pattern)
    {
        if (!pattern.IsMatch(value))
        {
            problems.Add($"{path}: '{value}' is invalid");
        }
    }

    private static void CheckColumns(List<string> problems, string path, int columns)
    {
        if (columns is < 1 or > 4)
        {
            problems.Add($"{path}: must be within 1..4");
        }
    }

    /// <summary>枚举在契约中的字符串名称。</summary>
    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonSerializer.Serialize(value, SchemaJson.Options).Trim('"');

    [GeneratedRegex("^[a-z][a-zA-Z0-9]*$")]
    private static partial Regex SystemKeyPattern();

    [GeneratedRegex("^ext\\.[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex CustomKeyPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex ObjectCodePattern();

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex SnakeCodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$")]
    private static partial Regex ResourceKeyPattern();

    [GeneratedRegex(@"^-?\d{1,12}(\.\d{1,6})?$")]
    private static partial Regex DecimalPattern();

    [GeneratedRegex(@"^-?\d{1,16}$")]
    private static partial Regex IntegerStringPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex DateTimePattern();
}
