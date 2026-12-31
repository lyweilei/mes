using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NpgsqlTypes;
using Platform.Kernel.Data;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Lists;

/// <summary>一个类型明确的 SQL 参数（类型显式给出，不靠推断）。</summary>
internal sealed record SqlParameterValue(object Value, NpgsqlDbType Type);

/// <summary>构造好的列表查询：计数语句、取页语句、参数，以及取页语句中各预置字段列的别名。</summary>
internal sealed record ListQuerySql(
    string CountSql,
    string PageSql,
    IReadOnlyDictionary<string, SqlParameterValue> Parameters,
    IReadOnlyList<(string Alias, ListFieldSchema Field)> SystemColumns);

/// <summary>
/// 动态列表的 SQL 构造（契约 §7，ADR 0015）。前提：请求已经过 <see cref="SchemaChecker.CheckListQuery"/> 校验（字段白名单、运算符、值的形式）。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>用户给出的值一律作为参数传入；SQL 中的标识符只来自业务对象注册表（表名）与预置字段键（列名），并经过格式校验后加引号</item>
/// <item>自定义字段编码也作为参数传入（<c>ext -&gt;&gt; @k</c>）；等于、在列表中、多选包含 / 有交集用 <c>ext @&gt; @p</c> / <c>ext @&gt; ANY(@p)</c>，
/// 可走 GIN 索引 <c>gx_&lt;表&gt;_ext</c>。RLS 下能用上该索引的前提是 <c>jsonb_contains</c> 被标为 LEAKPROOF（ADR 0022）</item>
/// <item>预置必填字段排序不加 <c>NULLIF</c> 与 <c>NULLS LAST</c>，使 <c>(tenant_id, 列)</c> 索引能直接提供顺序（ADR 0022）</item>
/// <item>不写 <c>tenant_id</c> 条件：租户隔离由事务内的 RLS 变量与策略保证（docs/standards/01 §5）</item>
/// </list>
/// </remarks>
internal sealed partial class ListQuerySqlBuilder
{
    public const string IdAlias = "id";
    public const string ExtAlias = "ext";

    /// <summary>自定义小数值的格式（契约 §4.3）：不符的历史值按空值处理，不让类型转换报错。</summary>
    private const string DecimalRegex = @"'^-?[0-9]{1,12}(\.[0-9]{1,6})?$'";

    private const string DateRegex = "'^[0-9]{4}-[0-9]{2}-[0-9]{2}$'";

    private const string DateTimeRegex = @"'^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})$'";

    private const string Ext = "t.\"" + ExtensionColumn.ColumnName + "\"";

    private readonly Dictionary<string, SqlParameterValue> _parameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _keyParameters = new(StringComparer.Ordinal);
    private readonly IReadOnlySet<string> _neverEmpty;

    private ListQuerySqlBuilder(IReadOnlySet<string> neverEmpty)
    {
        _neverEmpty = neverEmpty;
    }

    /// <summary>构造查询。</summary>
    /// <param name="tableName">带 schema 的表名，如 <c>basedata.material</c>（来自业务对象注册表）。</param>
    /// <param name="schema">列表 Schema。</param>
    /// <param name="request">已校验的请求。</param>
    /// <param name="sort">实际使用的排序（请求未给时为默认排序）。</param>
    /// <param name="page">页码，从 1 开始。</param>
    /// <param name="pageSize">每页条数。</param>
    /// <param name="restrictToIds">数据范围：只返回这些 ID 的行；<see langword="null"/> 不限制。</param>
    /// <param name="neverEmpty">值必然非空（非 null、非空串）的预置字段键，见 <see cref="NeverEmptyFields"/>；排序时不必为空值调整顺序。</param>
    public static ListQuerySql Build(
        string tableName,
        ListSchema schema,
        ListQueryRequest request,
        IReadOnlyList<SortSpec> sort,
        int page,
        int pageSize,
        IReadOnlySet<string>? neverEmpty = null,
        IReadOnlySet<Guid>? restrictToIds = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        return Build(tableName, schema, request.Filters ?? [], sort, pageSize, (long)(page - 1) * pageSize, neverEmpty, restrictToIds);
    }

    /// <summary>
    /// 值必然非空的字段：预置且必填的字段，以及预置字段中声明 <c>NeverEmpty</c> 的（物料编码：必填由编码规则决定，但领域层不允许空编码）。必填由保存时的表单校验保证（<c>FormSubmission.Validate</c>，空串同样判为未填），
    /// 自定义字段可能在已有数据之后才改为必填，不算在内。
    /// </summary>
    public static IReadOnlySet<string> NeverEmptyFields(ObjectFieldSet fieldSet)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);
        return fieldSet.Fields
            .Where(field => field.Source == FieldSource.System && (field.Required || field.NeverEmpty))
            .Select(field => field.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// 构造不分页的取行查询（导出，BE-011）：条件与排序与列表查询相同，<paramref name="limit"/> 为 <see langword="null"/> 时不限行数。
    /// 只用 <see cref="ListQuerySql.PageSql"/>。
    /// </summary>
    public static ListQuerySql BuildRows(
        string tableName,
        ListSchema schema,
        IReadOnlyList<FilterCondition> filters,
        IReadOnlyList<SortSpec> sort,
        int? limit,
        IReadOnlySet<string>? neverEmpty = null,
        IReadOnlySet<Guid>? restrictToIds = null)
    {
        if (limit is { } value)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        }

        return Build(tableName, schema, filters, sort, limit, offset: null, neverEmpty, restrictToIds);
    }

    private static ListQuerySql Build(
        string tableName,
        ListSchema schema,
        IReadOnlyList<FilterCondition> filters,
        IReadOnlyList<SortSpec> sort,
        int? limit,
        long? offset,
        IReadOnlySet<string>? neverEmpty,
        IReadOnlySet<Guid>? restrictToIds)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(sort);

        var builder = new ListQuerySqlBuilder(neverEmpty ?? new HashSet<string>());
        var fields = schema.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var from = $"FROM {QuoteTable(tableName)} AS t";

        var conditions = filters
            .Select(condition => builder.Condition(Lookup(fields, condition.Field), condition))
            .Where(condition => condition is not null)
            .ToList();
        if (restrictToIds is not null)
        {
            // 数据范围：只能看到可见 ID 之内的行（空集即什么都看不到）
            conditions.Add($"t.\"id\" = ANY({builder.Add(restrictToIds.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid)})");
        }

        var where = conditions.Count == 0 ? string.Empty : " WHERE " + string.Join(" AND ", conditions);

        var orderBy = string.Join(
            ", ",
            sort.Select(spec => builder.SortKey(Lookup(fields, spec.Field), spec.Direction)).Append("t.\"id\" ASC"));

        var systemColumns = schema.Fields
            .Where(field => field.Source == FieldSource.System)
            .Select((field, index) => (Alias: "f" + index.ToString(CultureInfo.InvariantCulture), Field: field))
            .ToList();
        var select = new StringBuilder($"SELECT t.\"id\" AS \"{IdAlias}\"");
        foreach (var (alias, field) in systemColumns)
        {
            select.Append(CultureInfo.InvariantCulture, $", {Column(field)} AS \"{alias}\"");
        }

        select.Append(CultureInfo.InvariantCulture, $", {Ext} AS \"{ExtAlias}\"");

        var paging = new StringBuilder();
        if (limit is { } rows)
        {
            paging.Append(CultureInfo.InvariantCulture, $" LIMIT {builder.Add(rows, NpgsqlDbType.Integer)}");
        }

        if (offset is { } skip)
        {
            paging.Append(CultureInfo.InvariantCulture, $" OFFSET {builder.Add(skip, NpgsqlDbType.Bigint)}");
        }

        return new ListQuerySql(
            $"SELECT count(*) {from}{where}",
            $"{select} {from}{where} ORDER BY {orderBy}{paging}",
            builder._parameters,
            systemColumns);
    }

    /// <summary>LIKE 模式转义：<c>\</c>、<c>%</c>、<c>_</c> 前加 <c>\</c>（契约 §7.2：由后端转义，前端原样传）。</summary>
    public static string EscapeLike(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
    }

    /// <summary><c>schema.table</c> → <c>"schema"."table"</c>；只接受小写蛇形标识符。</summary>
    public static string QuoteTable(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        var parts = tableName.Split('.');
        if (parts.Length != 2)
        {
            throw new InvalidOperationException($"业务对象的表名必须带 schema：{tableName}");
        }

        return $"{QuoteIdentifier(parts[0])}.{QuoteIdentifier(parts[1])}";
    }

    private static string QuoteIdentifier(string identifier) =>
        IdentifierPattern().IsMatch(identifier)
            ? $"\"{identifier}\""
            : throw new InvalidOperationException($"不合法的 SQL 标识符：{identifier}");

    private static ListFieldSchema Lookup(Dictionary<string, ListFieldSchema> fields, string key) =>
        fields.TryGetValue(key, out var field) ? field : throw new InvalidOperationException($"字段 {key} 不在列表 Schema 中（请求应先经过校验）。");

    /// <summary>预置字段的列：字段键的蛇形（与 EF 命名约定一致，ADR 0009）。</summary>
    private static string Column(ListFieldSchema field) => "t." + QuoteIdentifier(SnakeCase.Convert(field.Key));

    private static bool IsCustom(ListFieldSchema field) => field.Source == FieldSource.Custom;

    private static bool IsTextual(FieldType type) => type is FieldType.Text or FieldType.Textarea or FieldType.Select;

    private static bool IsArray(FieldType type) => type is FieldType.MultiSelect or FieldType.MultiReference or FieldType.Attachment or FieldType.Image;

    private string Add(object value, NpgsqlDbType type)
    {
        var name = "p" + _parameters.Count.ToString(CultureInfo.InvariantCulture);
        _parameters.Add(name, new SqlParameterValue(value, type));
        return "@" + name;
    }

    /// <summary>自定义字段编码的参数（同一字段只建一个）。</summary>
    private string KeyOf(ListFieldSchema field)
    {
        if (!_keyParameters.TryGetValue(field.Key, out var parameter))
        {
            var code = CustomFields.CodeOf(field.Key) ?? throw new InvalidOperationException($"不是自定义字段键：{field.Key}");
            parameter = Add(code, NpgsqlDbType.Text);
            _keyParameters.Add(field.Key, parameter);
        }

        return parameter;
    }

    /// <summary>自定义字段的 jsonb 值：<c>t.ext -&gt; @k</c>。</summary>
    private string JsonOf(ListFieldSchema field) => $"({Ext} -> {KeyOf(field)})";

    /// <summary>自定义字段的文本值：<c>t.ext -&gt;&gt; @k</c>。</summary>
    private string TextOf(ListFieldSchema field) => $"({Ext} ->> {KeyOf(field)})";

    /// <summary>字段值的 SQL 表达式，用于比较与排序。自定义字段按类型转换，不符合类型的历史值视为空值。</summary>
    private string ValueOf(ListFieldSchema field)
    {
        if (!IsCustom(field))
        {
            return Column(field);
        }

        var text = TextOf(field);
        return field.Type switch
        {
            FieldType.Text or FieldType.Textarea or FieldType.Select or FieldType.Reference => text,
            FieldType.Integer => $"(CASE WHEN jsonb_typeof({JsonOf(field)}) = 'number' THEN {text}::numeric END)",
            FieldType.Decimal or FieldType.Money => $"(CASE WHEN {text} ~ {DecimalRegex} THEN {text}::numeric END)",
            FieldType.Date => $"((CASE WHEN {text} ~ {DateRegex} THEN {text} END) COLLATE \"C\")",
            FieldType.DateTime => $"(CASE WHEN {text} ~ {DateTimeRegex} THEN {text}::timestamptz END)",
            FieldType.Switch => $"(CASE WHEN jsonb_typeof({JsonOf(field)}) = 'boolean' THEN {text}::boolean END)",
            _ => throw Unsupported(field, "value"),
        };
    }

    /// <summary>为空：<c>null</c>、空字符串、空数组（契约 §7.2）。表达式本身不会得到 NULL，可安全取反。</summary>
    private string EmptyOf(ListFieldSchema field)
    {
        if (IsCustom(field))
        {
            return IsArray(field.Type)
                ? $"(CASE WHEN jsonb_typeof({JsonOf(field)}) = 'array' THEN jsonb_array_length({JsonOf(field)}) ELSE 0 END) = 0"
                : $"COALESCE({TextOf(field)}, '') = ''";
        }

        var column = Column(field);
        if (IsArray(field.Type))
        {
            return $"COALESCE(cardinality({column}), 0) = 0";
        }

        return IsTextual(field.Type) ? $"COALESCE({column}, '') = ''" : $"{column} IS NULL";
    }

    private string NotEmptyOf(ListFieldSchema field) => $"NOT ({EmptyOf(field)})";

    /// <summary>
    /// 一个排序键（契约 §7.3：空值排在最后，两个方向都是）。文本类的空字符串按空值处理：<c>NULLIF(值, '') … NULLS LAST</c>。
    /// 值必然非空的预置字段直接按列排序、不写 <c>NULLS LAST</c>，顺序相同，但能由 <c>(tenant_id, 列)</c> B 树索引正向 / 反向扫描直接提供，
    /// 不必数完本租户的全部行再取前 N 条。
    /// </summary>
    private string SortKey(ListFieldSchema field, SortDirection direction)
    {
        var order = direction == SortDirection.Desc ? "DESC" : "ASC";
        if (!IsCustom(field) && _neverEmpty.Contains(field.Key))
        {
            return $"{Column(field)} {order}";
        }

        var value = IsTextual(field.Type) ? $"NULLIF({ValueOf(field)}, '')" : ValueOf(field);
        return $"{value} {order} NULLS LAST";
    }

    /// <summary>一个筛选条件；<c>between</c> 两端都为 null 时没有限制，返回 <see langword="null"/>。</summary>
    private string? Condition(ListFieldSchema field, FilterCondition condition)
    {
        var value = condition.Value ?? default;
        return condition.Operator switch
        {
            FilterOperator.IsEmpty => EmptyOf(field),
            FilterOperator.IsNotEmpty => NotEmptyOf(field),
            FilterOperator.Eq => Equal(field, value),
            FilterOperator.Ne => $"({NotEmptyOf(field)} AND {ValueOf(field)} <> {Scalar(field, value)})",
            FilterOperator.Contains when field.Type is FieldType.MultiSelect or FieldType.MultiReference => ArrayContains(field, value),
            FilterOperator.Contains => $"{ValueOf(field)} ILIKE {Like(value, prefix: false)} ESCAPE '\\'",
            FilterOperator.NotContains => $"({NotEmptyOf(field)} AND {ValueOf(field)} NOT ILIKE {Like(value, prefix: false)} ESCAPE '\\')",
            FilterOperator.StartsWith => $"{ValueOf(field)} ILIKE {Like(value, prefix: true)} ESCAPE '\\'",
            FilterOperator.In when field.Type is FieldType.MultiSelect or FieldType.MultiReference => ArrayOverlaps(field, value),
            FilterOperator.In when IsContainable(field) => $"{Ext} @> ANY({ContainmentsOf(field, value, asArray: false)})",
            FilterOperator.In => $"{ValueOf(field)} = ANY({Array(field, value)})",
            FilterOperator.NotIn when field.Type is FieldType.MultiSelect or FieldType.MultiReference => $"({NotEmptyOf(field)} AND NOT {ArrayOverlaps(field, value)})",
            FilterOperator.NotIn => $"({NotEmptyOf(field)} AND {ValueOf(field)} <> ALL({Array(field, value)}))",
            FilterOperator.Gt => $"{ValueOf(field)} > {Scalar(field, value)}",
            FilterOperator.Gte => $"{ValueOf(field)} >= {Scalar(field, value)}",
            FilterOperator.Lt => $"{ValueOf(field)} < {Scalar(field, value)}",
            FilterOperator.Lte => $"{ValueOf(field)} <= {Scalar(field, value)}",
            FilterOperator.Between => Between(field, value),
            _ => throw Unsupported(field, condition.Operator.ToString()),
        };
    }

    /// <summary>可用 jsonb 包含表达「等于」的自定义字段：文本、单选、引用、整数、开关。</summary>
    private static bool IsContainable(ListFieldSchema field) =>
        IsCustom(field) && field.Type is FieldType.Text or FieldType.Select or FieldType.Reference or FieldType.Integer or FieldType.Switch;

    /// <summary>等于。<see cref="IsContainable"/> 的字段用 jsonb 包含（<c>ext @&gt; {"code": 值}</c>），可走 GIN 索引。</summary>
    private string Equal(ListFieldSchema field, JsonElement value) =>
        IsContainable(field)
            ? $"{Ext} @> {ContainmentOf(field, JsonOfValue(field, value))}"
            : $"{ValueOf(field)} = {Scalar(field, value)}";

    /// <summary>筛选值 → 与 <c>ext</c> 中存储形态一致的 JSON 值（整数为数字、开关为布尔、引用为规范 UUID 文本）。</summary>
    private static JsonValue JsonOfValue(ListFieldSchema field, JsonElement value) => field.Type switch
    {
        FieldType.Integer => JsonValue.Create(value.GetInt64()),
        FieldType.Switch => JsonValue.Create(value.GetBoolean()),
        FieldType.Reference => JsonValue.Create(Guid.ParseExact(value.GetString()!, "D").ToString("D")), // 已校验为 UUID
        _ => JsonValue.Create(value.GetString()!), // 已校验为字符串；值非 null，Create 不会返回 null
    };

    /// <summary>多选「含有该选项」。</summary>
    private string ArrayContains(ListFieldSchema field, JsonElement value)
    {
        if (IsCustom(field))
        {
            return $"{Ext} @> {ContainmentOf(field, new JsonArray(JsonValue.Create(value.GetString())))}";
        }

        return $"{Scalar(field, value)} = ANY({Column(field)})";
    }

    /// <summary>
    /// 多选「与给定集合有交集」。自定义字段写作「含有其中任一项」：<c>ext @&gt; ANY({"code": ["a"]}, {"code": ["b"]})</c>，
    /// 可走 GIN 索引（位图扫描逐项查索引再合并）；与 <c>jsonb_exists_any</c> 语义相同，非数组的值不匹配。
    /// </summary>
    private string ArrayOverlaps(ListFieldSchema field, JsonElement value)
    {
        if (IsCustom(field))
        {
            return $"({Ext} @> ANY({ContainmentsOf(field, value, asArray: true)}))";
        }

        if (field.Type == FieldType.MultiReference)
        {
            var ids = Add(value.EnumerateArray().Select(item => Guid.ParseExact(item.GetString()!, "D")).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            return $"({Column(field)} && {ids})";
        }

        var values = Add(value.EnumerateArray().Select(item => item.GetString()!).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        return $"({Column(field)} && {values})";
    }

    /// <summary><c>in</c> 的各项 → jsonb 数组参数，每项为 <c>{"code": 值}</c>（多选为 <c>{"code": [值]}</c>）。</summary>
    private string ContainmentsOf(ListFieldSchema field, JsonElement values, bool asArray)
    {
        var code = CustomFields.CodeOf(field.Key)!; // 调用方已确认是自定义字段
        var items = values.EnumerateArray()
            .Select(item => asArray ? new JsonArray(JsonValue.Create(item.GetString())) : (JsonNode)JsonOfValue(field, item))
            .Select(node => new JsonObject { [code] = node }.ToJsonString())
            .ToArray();
        return Add(items, NpgsqlDbType.Array | NpgsqlDbType.Jsonb);
    }

    /// <summary>范围：两端都含；<c>datetime</c> 为左闭右开（契约 §7.2）。</summary>
    private string? Between(ListFieldSchema field, JsonElement value)
    {
        var from = value[0];
        var to = value[1];
        var parts = new List<string>(2);
        if (from.ValueKind != JsonValueKind.Null)
        {
            parts.Add($"{ValueOf(field)} >= {Scalar(field, from)}");
        }

        if (to.ValueKind != JsonValueKind.Null)
        {
            parts.Add($"{ValueOf(field)} {(field.Type == FieldType.DateTime ? "<" : "<=")} {Scalar(field, to)}");
        }

        return parts.Count == 0 ? null : $"({string.Join(" AND ", parts)})";
    }

    private string ContainmentOf(ListFieldSchema field, JsonNode value)
    {
        var code = CustomFields.CodeOf(field.Key)!; // 调用方已确认是自定义字段
        var json = new JsonObject { [code] = value }.ToJsonString();
        return Add(json, NpgsqlDbType.Jsonb);
    }

    private string Like(JsonElement value, bool prefix)
    {
        var escaped = EscapeLike(value.GetString()!); // 已校验为字符串
        return Add(prefix ? escaped + "%" : "%" + escaped + "%", NpgsqlDbType.Text);
    }

    private string Scalar(ListFieldSchema field, JsonElement value)
    {
        var (parameter, type) = Convert(field, value);
        return Add(parameter, type);
    }

    private string Array(ListFieldSchema field, JsonElement value)
    {
        var items = value.EnumerateArray().Select(item => Convert(field, item)).ToList();
        var type = items.Count > 0 ? items[0].Type : NpgsqlDbType.Text;
        var array = System.Array.CreateInstance(items.Count > 0 ? items[0].Value.GetType() : typeof(string), items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            array.SetValue(items[index].Value, index);
        }

        return Add(array, NpgsqlDbType.Array | type);
    }

    /// <summary>
    /// 筛选单值 → 参数。类型与 <see cref="ValueOf"/> 一致：预置字段与列类型一致（可走 B-tree 索引），
    /// 自定义字段的整数 / 小数用 numeric，日期用文本（<c>YYYY-MM-DD</c> 按 C 排序规则比较即日期先后），日期时间统一转为 UTC。
    /// </summary>
    private static (object Value, NpgsqlDbType Type) Convert(ListFieldSchema field, JsonElement value)
    {
        var custom = IsCustom(field);
        return field.Type switch
        {
            FieldType.Text or FieldType.Textarea or FieldType.Select or FieldType.MultiSelect => (value.GetString()!, NpgsqlDbType.Text),
            FieldType.Reference when custom => (Guid.ParseExact(value.GetString()!, "D").ToString("D"), NpgsqlDbType.Text),
            FieldType.Reference or FieldType.MultiReference => (Guid.ParseExact(value.GetString()!, "D"), NpgsqlDbType.Uuid),
            FieldType.Integer when custom => ((decimal)value.GetInt64(), NpgsqlDbType.Numeric),
            FieldType.Integer => (value.GetInt64(), NpgsqlDbType.Bigint),
            FieldType.Decimal or FieldType.Money => (decimal.Parse(value.GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture), NpgsqlDbType.Numeric),
            FieldType.Date when custom => (value.GetString()!, NpgsqlDbType.Text),
            FieldType.Date => (DateOnly.ParseExact(value.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), NpgsqlDbType.Date),
            FieldType.DateTime => (DateTimeOffset.Parse(value.GetString()!, CultureInfo.InvariantCulture).ToUniversalTime(), NpgsqlDbType.TimestampTz),
            FieldType.Switch => (value.GetBoolean(), NpgsqlDbType.Boolean),
            _ => throw Unsupported(field, "parameter"),
        };
    }

    private static InvalidOperationException Unsupported(ListFieldSchema field, string what) =>
        new($"动态列表不支持字段 {field.Key}（{field.Type}）的 {what}。");

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex IdentifierPattern();
}
