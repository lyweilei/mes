using System.Text.Json;
using NpgsqlTypes;
using Platform.Kernel.Metadata.Lists;
using Platform.Kernel.Schemas;

using SortDirection = Platform.Kernel.Schemas.SortDirection;

namespace Platform.Kernel.Metadata.UnitTests.Lists;

/// <summary>动态列表 SQL 构造（契约 §7，BE-010）：每个运算符的语义、参数化、标识符来源、排序与分页。</summary>
public class ListQuerySqlBuilderTests
{
    private const string From = "FROM \"basedata\".\"material\" AS t";

    private static readonly ListSchema _schema = ListTestFields.Schema();

    public static TheoryData<string, FilterOperator> AllFilterableOperators()
    {
        var data = new TheoryData<string, FilterOperator>();
        foreach (var field in _schema.Fields.Where(field => field.Filterable == true))
        {
            foreach (var op in field.Operators!)
            {
                data.Add(field.Key, op);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllFilterableOperators))]
    public void Build_EveryTypeAndOperator_IsParameterisedAndValid(string key, FilterOperator op)
    {
        var field = _schema.Fields.Single(item => item.Key == key);
        var condition = new FilterCondition { Field = key, Operator = op, Value = SampleValue(field, op) };
        var request = new ListQueryRequest { Filters = [condition] };
        SchemaChecker.CheckListQuery(_schema, request).ShouldBeEmpty("样例值本身应能通过白名单校验");

        var sql = Build(request);

        sql.CountSql.ShouldStartWith($"SELECT count(*) {From} WHERE ");
        sql.PageSql.ShouldContain($"{From} WHERE ");
        foreach (var name in sql.Parameters.Keys)
        {
            sql.PageSql.ShouldContain("@" + name);
        }

        // 用户给出的值只出现在参数里，不出现在 SQL 文本中
        sql.PageSql.ShouldNotContain("v'1");
        sql.PageSql.ShouldNotContain("2026-12-0");
        sql.PageSql.ShouldNotContain("1.5");
    }

    [Fact]
    public void Build_SystemTextOperators()
    {
        Where("code", FilterOperator.Eq, "X").ShouldBe("t.\"code\" = @p0");
        Where("code", FilterOperator.Ne, "X").ShouldBe("(NOT (COALESCE(t.\"code\", '') = '') AND t.\"code\" <> @p0)");
        Where("code", FilterOperator.Contains, "X").ShouldBe("t.\"code\" ILIKE @p0 ESCAPE '\\'");
        Where("code", FilterOperator.NotContains, "X").ShouldBe("(NOT (COALESCE(t.\"code\", '') = '') AND t.\"code\" NOT ILIKE @p0 ESCAPE '\\')");
        Where("code", FilterOperator.StartsWith, "X").ShouldBe("t.\"code\" ILIKE @p0 ESCAPE '\\'");
        Where("code", FilterOperator.In, Strings("X", "Y")).ShouldBe("t.\"code\" = ANY(@p0)");
        Where("code", FilterOperator.IsEmpty, null).ShouldBe("COALESCE(t.\"code\", '') = ''");
        Where("code", FilterOperator.IsNotEmpty, null).ShouldBe("NOT (COALESCE(t.\"code\", '') = '')");
        Where("status", FilterOperator.NotIn, Strings("a")).ShouldBe("(NOT (COALESCE(t.\"status\", '') = '') AND t.\"status\" <> ALL(@p0))");
    }

    [Fact]
    public void Build_LikePatterns_EscapeWildcardsAndAreCaseInsensitive()
    {
        Parameter("code", FilterOperator.Contains, "a%_\\b").ShouldBe(new SqlParameterValue("%a\\%\\_\\\\b%", NpgsqlDbType.Text));
        Parameter("code", FilterOperator.StartsWith, "ab").ShouldBe(new SqlParameterValue("ab%", NpgsqlDbType.Text));
        ListQuerySqlBuilder.EscapeLike("100%_\\").ShouldBe("100\\%\\_\\\\");
    }

    [Fact]
    public void Build_SystemTypedColumns_UseColumnTypedParameters()
    {
        Where("qty", FilterOperator.Gt, 7).ShouldBe("t.\"qty\" > @p0");
        Parameter("qty", FilterOperator.Gt, 7).ShouldBe(new SqlParameterValue(7L, NpgsqlDbType.Bigint));
        Parameter("price", FilterOperator.Lte, "12.50").ShouldBe(new SqlParameterValue(12.50m, NpgsqlDbType.Numeric));
        Where("qty", FilterOperator.IsEmpty, null).ShouldBe("t.\"qty\" IS NULL");

        Where("supplyDate", FilterOperator.Between, Strings("2026-12-01", "2026-12-31"))
            .ShouldBe("(t.\"supply_date\" >= @p0 AND t.\"supply_date\" <= @p1)");
        Parameter("supplyDate", FilterOperator.Eq, "2026-12-01").ShouldBe(new SqlParameterValue(new DateOnly(2026, 12, 1), NpgsqlDbType.Date));

        // 日期时间左闭右开，参数一律转为 UTC
        Where("createdAt", FilterOperator.Between, Strings("2026-12-01T00:00:00+08:00", "2026-12-11T00:00:00+08:00"))
            .ShouldBe("(t.\"created_at\" >= @p0 AND t.\"created_at\" < @p1)");
        var at = Parameter("createdAt", FilterOperator.Gte, "2026-12-01T08:00:00+08:00");
        at.Type.ShouldBe(NpgsqlDbType.TimestampTz);
        at.Value.ShouldBe(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        ((DateTimeOffset)at.Value).Offset.ShouldBe(TimeSpan.Zero);

        Where("isKey", FilterOperator.Eq, true).ShouldBe("t.\"is_key\" = @p0");
        Parameter("isKey", FilterOperator.Eq, true).ShouldBe(new SqlParameterValue(true, NpgsqlDbType.Boolean));
    }

    [Fact]
    public void Build_SystemArrays()
    {
        Where("tags", FilterOperator.Contains, "a").ShouldBe("@p0 = ANY(t.\"tags\")");
        Where("tags", FilterOperator.In, Strings("a", "b")).ShouldBe("(t.\"tags\" && @p0)");
        Where("tags", FilterOperator.NotIn, Strings("a")).ShouldBe("(NOT (COALESCE(cardinality(t.\"tags\"), 0) = 0) AND NOT (t.\"tags\" && @p0))");
        Where("files", FilterOperator.IsEmpty, null).ShouldBe("COALESCE(cardinality(t.\"files\"), 0) = 0");

        var array = Parameter("tags", FilterOperator.In, Strings("a", "b"));
        array.Type.ShouldBe(NpgsqlDbType.Array | NpgsqlDbType.Text);
        ((string[])array.Value).ShouldBe(["a", "b"]);
    }

    [Fact]
    public void Build_SystemMultiReference_UsesUuidArrayColumn()
    {
        const string id = "01939c5e-0000-7000-8000-000000000201";
        Where("members", FilterOperator.Contains, id).ShouldBe("@p0 = ANY(t.\"members\")");
        Parameter("members", FilterOperator.Contains, id).ShouldBe(new SqlParameterValue(Guid.Parse(id), NpgsqlDbType.Uuid));
        Where("members", FilterOperator.In, Strings(id)).ShouldBe("(t.\"members\" && @p0)");
        var array = Parameter("members", FilterOperator.In, Strings(id));
        array.Type.ShouldBe(NpgsqlDbType.Array | NpgsqlDbType.Uuid);
        ((Guid[])array.Value).ShouldBe([Guid.Parse(id)]);
        Where("members", FilterOperator.IsEmpty, null).ShouldBe("COALESCE(cardinality(t.\"members\"), 0) = 0");
    }

    [Fact]
    public void Build_CustomEquality_UsesJsonbContainmentForGinIndex()
    {
        Where("ext.text", FilterOperator.Eq, "X").ShouldBe("t.\"ext\" @> @p0");
        Parameter("ext.text", FilterOperator.Eq, "X").ShouldBe(new SqlParameterValue("{\"text\":\"X\"}", NpgsqlDbType.Jsonb));
        Parameter("ext.int", FilterOperator.Eq, 7).ShouldBe(new SqlParameterValue("{\"int\":7}", NpgsqlDbType.Jsonb));
        Parameter("ext.flag", FilterOperator.Eq, false).ShouldBe(new SqlParameterValue("{\"flag\":false}", NpgsqlDbType.Jsonb));
        Parameter("ext.grade", FilterOperator.Eq, "a").ShouldBe(new SqlParameterValue("{\"grade\":\"a\"}", NpgsqlDbType.Jsonb));
        Parameter("ext.colors", FilterOperator.Contains, "a").ShouldBe(new SqlParameterValue("{\"colors\":[\"a\"]}", NpgsqlDbType.Jsonb));
    }

    [Fact]
    public void Build_CustomTextOperators_ReadValueByParameterisedKey()
    {
        var sql = Build(new ListQueryRequest { Filters = [Condition("ext.text", FilterOperator.Contains, "X")] });

        WhereOf(sql).ShouldBe("(t.\"ext\" ->> @p0) ILIKE @p1 ESCAPE '\\'");
        sql.Parameters["p0"].ShouldBe(new SqlParameterValue("text", NpgsqlDbType.Text));
        Where("ext.text", FilterOperator.IsEmpty, null).ShouldBe("COALESCE((t.\"ext\" ->> @p0), '') = ''");
        Where("ext.text", FilterOperator.Ne, "X").ShouldBe("(NOT (COALESCE((t.\"ext\" ->> @p0), '') = '') AND (t.\"ext\" ->> @p0) <> @p1)");
        Where("ext.text", FilterOperator.NotIn, Strings("a")).ShouldBe("(NOT (COALESCE((t.\"ext\" ->> @p0), '') = '') AND (t.\"ext\" ->> @p0) <> ALL(@p1))");
    }

    [Fact]
    public void Build_CustomIn_UsesJsonbContainmentOfAnyItemForGinIndex()
    {
        Where("ext.grade", FilterOperator.In, Strings("a", "b")).ShouldBe("t.\"ext\" @> ANY(@p0)");
        Where("ext.text", FilterOperator.In, Strings("x")).ShouldBe("t.\"ext\" @> ANY(@p0)");

        var grades = Parameter("ext.grade", FilterOperator.In, Strings("a", "b"));
        grades.Type.ShouldBe(NpgsqlDbType.Array | NpgsqlDbType.Jsonb);
        ((string[])grades.Value).ShouldBe(["{\"grade\":\"a\"}", "{\"grade\":\"b\"}"]);
    }

    [Fact]
    public void Build_CustomNumbersAndDates_AreCastSafely()
    {
        Where("ext.int", FilterOperator.Gt, 7)
            .ShouldBe("(CASE WHEN jsonb_typeof((t.\"ext\" -> @p0)) = 'number' THEN (t.\"ext\" ->> @p0)::numeric END) > @p1");
        Parameter("ext.int", FilterOperator.Gt, 7).ShouldBe(new SqlParameterValue(7m, NpgsqlDbType.Numeric));

        Where("ext.dec", FilterOperator.Gte, "1.5").ShouldContain("~ '^-?[0-9]{1,12}(\\.[0-9]{1,6})?$' THEN (t.\"ext\" ->> @p0)::numeric END) >= @p1");
        Parameter("ext.dec", FilterOperator.Gte, "1.5").ShouldBe(new SqlParameterValue(1.5m, NpgsqlDbType.Numeric));

        // 自定义日期按 YYYY-MM-DD 文本、C 排序规则比较（等价于日期先后，不符格式的值视为空值，不会让查询报错）
        Where("ext.day", FilterOperator.Lte, "2026-12-01").ShouldContain("COLLATE \"C\") <= @p1");
        Parameter("ext.day", FilterOperator.Lte, "2026-12-01").ShouldBe(new SqlParameterValue("2026-12-01", NpgsqlDbType.Text));

        Where("ext.at", FilterOperator.Lt, "2026-12-01T00:00:00Z").ShouldContain("::timestamptz END) < @p1");
        Where("ext.flag", FilterOperator.Eq, true).ShouldBe("t.\"ext\" @> @p0");
    }

    [Fact]
    public void Build_CustomArrays()
    {
        // 有交集 = 含有其中任一项，每项写作 {"编码": [值]}，可走 GIN 索引
        Where("ext.colors", FilterOperator.In, Strings("a", "b")).ShouldBe("(t.\"ext\" @> ANY(@p0))");
        ((string[])Parameter("ext.colors", FilterOperator.In, Strings("a", "b")).Value).ShouldBe(["{\"colors\":[\"a\"]}", "{\"colors\":[\"b\"]}"]);
        Where("ext.colors", FilterOperator.IsEmpty, null)
            .ShouldBe("(CASE WHEN jsonb_typeof((t.\"ext\" -> @p0)) = 'array' THEN jsonb_array_length((t.\"ext\" -> @p0)) ELSE 0 END) = 0");
        Where("ext.colors", FilterOperator.NotIn, Strings("a")).ShouldStartWith("(NOT ((CASE WHEN jsonb_typeof");
        Where("ext.colors", FilterOperator.NotIn, Strings("a")).ShouldEndWith("AND NOT (t.\"ext\" @> ANY(@p1)))");
    }

    [Fact]
    public void Build_BetweenWithOpenEnds()
    {
        Where("qty", FilterOperator.Between, Range(1, null)).ShouldBe("(t.\"qty\" >= @p0)");
        Where("qty", FilterOperator.Between, Range(null, 9)).ShouldBe("(t.\"qty\" <= @p0)");

        var unbounded = Build(new ListQueryRequest { Filters = [Condition("qty", FilterOperator.Between, Range(null, null))] });
        unbounded.CountSql.ShouldBe($"SELECT count(*) {From}");
    }

    [Fact]
    public void Build_MultipleFilters_AreJoinedWithAnd()
    {
        var sql = Build(new ListQueryRequest
        {
            Filters = [Condition("code", FilterOperator.Eq, "X"), Condition("qty", FilterOperator.Gt, 1)],
        });

        WhereOf(sql).ShouldBe("t.\"code\" = @p0 AND t.\"qty\" > @p1");
    }

    [Fact]
    public void Build_SelectsIdSystemColumnsAndExt_WithoutTenantFilter()
    {
        var sql = Build(new ListQueryRequest());

        sql.PageSql.ShouldStartWith("SELECT t.\"id\" AS \"id\", t.\"code\" AS \"f0\", t.\"remark\" AS \"f1\"");
        sql.PageSql.ShouldContain("t.\"supply_date\" AS \"f4\"");
        sql.PageSql.ShouldContain(", t.\"ext\" AS \"ext\" FROM");
        sql.SystemColumns.Select(column => column.Field.Key).ShouldBe(_schema.Fields.Where(field => field.Source == FieldSource.System).Select(field => field.Key));
        sql.PageSql.ShouldNotContain("tenant_id");
        sql.CountSql.ShouldNotContain("tenant_id");
    }

    [Fact]
    public void Build_Sort_NullsLastWithIdTiebreak()
    {
        var sql = Build(
            new ListQueryRequest(),
            [new SortSpec { Field = "code", Direction = SortDirection.Asc }, new SortSpec { Field = "ext.dec", Direction = SortDirection.Desc }]);

        sql.PageSql.ShouldContain("ORDER BY NULLIF(t.\"code\", '') ASC NULLS LAST, (CASE WHEN (t.\"ext\" ->> @p0) ~ ");
        sql.PageSql.ShouldContain("::numeric END) DESC NULLS LAST, t.\"id\" ASC LIMIT");
    }

    [Fact]
    public void Build_Sort_NeverEmptySystemField_SortsByPlainColumnSoTheIndexProvidesTheOrder()
    {
        var neverEmpty = new HashSet<string>(StringComparer.Ordinal) { "code", "ext.text" };

        Sort("code", SortDirection.Asc, neverEmpty).ShouldContain("ORDER BY t.\"code\" ASC, t.\"id\" ASC LIMIT");
        Sort("code", SortDirection.Desc, neverEmpty).ShouldContain("ORDER BY t.\"code\" DESC, t.\"id\" ASC LIMIT");

        // 只对预置字段生效：自定义字段即使在名单里也照常处理空值
        Sort("ext.text", SortDirection.Asc, neverEmpty).ShouldContain("ORDER BY NULLIF((t.\"ext\" ->> @p0), '') ASC NULLS LAST");
        Sort("code", SortDirection.Desc, new HashSet<string>()).ShouldContain("ORDER BY NULLIF(t.\"code\", '') DESC NULLS LAST");
    }

    [Fact]
    public void NeverEmptyFields_AreRequiredSystemFields()
    {
        var fields = ListTestFields.Create();
        fields = fields with
        {
            Fields = [.. fields.Fields.Select(field => field.Key is "code" or "ext.text" ? field with { Required = true } : field)],
        };

        ListQuerySqlBuilder.NeverEmptyFields(fields).ShouldBe(["code"], ignoreOrder: true);
    }

    [Fact]
    public void NeverEmptyFields_IncludeDeclaredNeverEmptySystemFields_ButNotCustomOnes()
    {
        var fields = ListTestFields.Create();
        fields = fields with
        {
            Fields = [.. fields.Fields.Select(field => field.Key is "code" or "ext.text" ? field with { NeverEmpty = true } : field)],
        };

        ListQuerySqlBuilder.NeverEmptyFields(fields).ShouldBe(["code"], ignoreOrder: true);
    }

    [Fact]
    public void Build_WithoutSort_StillOrdersById()
    {
        Build(new ListQueryRequest(), []).PageSql.ShouldContain("ORDER BY t.\"id\" ASC LIMIT");
    }

    [Fact]
    public void Build_Paging_UsesLimitOffsetParameters()
    {
        var sql = ListQuerySqlBuilder.Build(ListTestFields.TableName, _schema, new ListQueryRequest(), [], page: 3, pageSize: 50);

        sql.PageSql.ShouldEndWith("LIMIT @p0 OFFSET @p1");
        sql.Parameters["p0"].ShouldBe(new SqlParameterValue(50, NpgsqlDbType.Integer));
        sql.Parameters["p1"].ShouldBe(new SqlParameterValue(100L, NpgsqlDbType.Bigint));
    }

    [Theory]
    [InlineData("material")]
    [InlineData("basedata.material; DROP TABLE x")]
    [InlineData("Basedata.material")]
    [InlineData("basedata.\"material\"")]
    [InlineData("a.b.c")]
    public void QuoteTable_RejectsAnythingButSnakeCaseSchemaAndTable(string tableName)
    {
        Should.Throw<InvalidOperationException>(() => ListQuerySqlBuilder.QuoteTable(tableName));
    }

    [Fact]
    public void QuoteTable_QuotesBothParts()
    {
        ListQuerySqlBuilder.QuoteTable("basedata.material_category").ShouldBe("\"basedata\".\"material_category\"");
    }

    private static JsonElement? SampleValue(ListFieldSchema field, FilterOperator op)
    {
        object? scalar = field.Type switch
        {
            FieldType.Text or FieldType.Textarea => "v'1",
            FieldType.Select or FieldType.MultiSelect => "a",
            FieldType.MultiReference => "01939c5e-0000-7000-8000-000000000201",
            FieldType.Integer => 7,
            FieldType.Decimal => "1.5",
            FieldType.Date => "2026-12-01",
            FieldType.DateTime => "2026-12-01T08:00:00+08:00",
            FieldType.Switch => true,
            _ => null,
        };

        object? value = op switch
        {
            FilterOperator.IsEmpty or FilterOperator.IsNotEmpty => null,
            FilterOperator.In or FilterOperator.NotIn or FilterOperator.Between => new[] { scalar, scalar },
            _ => scalar,
        };

        return value is null ? null : JsonSerializer.SerializeToElement(value);
    }

    private static string[] Strings(params string[] values) => values;

    private static string Sort(string key, SortDirection direction, IReadOnlySet<string> neverEmpty) =>
        ListQuerySqlBuilder.Build(
            ListTestFields.TableName, _schema, new ListQueryRequest(), [new SortSpec { Field = key, Direction = direction }], page: 1, pageSize: 20, neverEmpty)
            .PageSql;

    private static object?[] Range(object? from, object? to) => [from, to];

    private static FilterCondition Condition(string key, FilterOperator op, object? value) =>
        new() { Field = key, Operator = op, Value = value is null ? null : JsonSerializer.SerializeToElement(value) };

    private static ListQuerySql Build(ListQueryRequest request, IReadOnlyList<SortSpec>? sort = null) =>
        ListQuerySqlBuilder.Build(ListTestFields.TableName, _schema, request, sort ?? [], page: 1, pageSize: 20);

    private static string Where(string key, FilterOperator op, object? value) =>
        WhereOf(Build(new ListQueryRequest { Filters = [Condition(key, op, value)] }));

    /// <summary>单个条件的最后一个用户参数（键参数在它之前）。</summary>
    private static SqlParameterValue Parameter(string key, FilterOperator op, object? value)
    {
        var sql = Build(new ListQueryRequest { Filters = [Condition(key, op, value)] });
        return sql.Parameters.Values.SkipLast(2).Last(); // 最后两个是 LIMIT / OFFSET
    }

    private static string WhereOf(ListQuerySql sql)
    {
        const string Marker = " WHERE ";
        var index = sql.CountSql.IndexOf(Marker, StringComparison.Ordinal);
        index.ShouldBeGreaterThan(0, sql.CountSql);
        return sql.CountSql[(index + Marker.Length)..];
    }
}
