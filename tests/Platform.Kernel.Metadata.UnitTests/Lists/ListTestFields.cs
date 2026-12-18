using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.UnitTests.Lists;

/// <summary>覆盖各字段类型的预置 + 自定义字段清单，供列表 Schema 与 SQL 构造测试共用。</summary>
internal static class ListTestFields
{
    public const string ObjectCode = "basedata.material";

    public const string TableName = "basedata.material";

    public static readonly IReadOnlyList<FieldOption> Choices =
    [
        new() { Value = "a", Label = "A" },
        new() { Value = "b", Label = "B" },
    ];

    public static ObjectFieldSet Create() => new(ObjectCode, "r-test", [.. SystemFields(), .. CustomFields()]);

    public static ListSchema Schema() => Platform.Kernel.Metadata.Lists.ListSchemaFactory.Create(Create());

    private static IEnumerable<ObjectField> SystemFields()
    {
        yield return System("code", FieldType.Text);
        yield return System("remark", FieldType.Textarea);
        yield return System("qty", FieldType.Integer);
        yield return System("price", FieldType.Decimal) with { Scale = 2 };
        yield return System("supplyDate", FieldType.Date);
        yield return System("createdAt", FieldType.DateTime);
        yield return System("status", FieldType.Select) with { Options = Choices };
        yield return System("tags", FieldType.MultiSelect) with { Options = Choices };
        yield return System("members", FieldType.MultiReference) with { Reference = new ReferenceOptions { ObjectCode = "basedata.department", LookupUrl = "/api/basedata/departments/lookup" } };
        yield return System("isKey", FieldType.Switch);
        yield return System("files", FieldType.Attachment);
    }

    private static IEnumerable<ObjectField> CustomFields()
    {
        yield return Custom("text", FieldType.Text);
        yield return Custom("note", FieldType.Textarea);
        yield return Custom("int", FieldType.Integer);
        yield return Custom("dec", FieldType.Decimal) with { Scale = 3 };
        yield return Custom("day", FieldType.Date);
        yield return Custom("at", FieldType.DateTime);
        yield return Custom("grade", FieldType.Select) with { Options = Choices };
        yield return Custom("colors", FieldType.MultiSelect) with { Options = Choices };
        yield return Custom("flag", FieldType.Switch);
        yield return Custom("hidden", FieldType.Text) with { Filterable = false, ListVisible = false };
        yield return Custom("list_only", FieldType.Text) with { Filterable = false, Exportable = false };
    }

    private static ObjectField System(string key, FieldType type) => new()
    {
        Key = key,
        Source = FieldSource.System,
        Type = type,
        LabelKey = $"field.basedata.material.{key.ToLowerInvariant()}",
        Filterable = true,
        ListVisible = true,
        Exportable = true,
    };

    private static ObjectField Custom(string code, FieldType type) => new()
    {
        Key = "ext." + code,
        Source = FieldSource.Custom,
        Type = type,
        Label = code,
        Filterable = true,
        ListVisible = true,
        Exportable = true,
    };
}
