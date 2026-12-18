using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>由字段清单产出的表单 Schema 符合契约（BE-009，契约 §4、§9）。</summary>
public class FormSchemaBuilderTests
{
    private static readonly IReadOnlyList<FieldOption> _options =
        [new FieldOption { Value = "a", Label = "A" }, new FieldOption { Value = "old", Label = "旧", Disabled = true }];

    /// <summary>预置字段 + 自定义字段 MVP 支持的全部类型。</summary>
    private static readonly ObjectFieldSet _fieldSet = new(
        "basedata.material",
        "r-abcd1234-2-ff",
        [
            new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.basedata.material.code", Required = true, Immutable = true, Rules = new FieldRules { MaxLength = 50 } },
            new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.basedata.material.name", Required = true },
            Custom("customer_part_no", FieldType.Text, rules: new FieldRules { MaxLength = 20, Pattern = "[A-Z]{2}-\\d{1,6}" }),
            Custom("remark", FieldType.Textarea),
            Custom("shelf_life_days", FieldType.Integer, rules: new FieldRules { Min = "1", Max = "3650" }),
            Custom("safety_stock", FieldType.Decimal, scale: 3),
            Custom("first_used_on", FieldType.Date),
            Custom("inspected_at", FieldType.DateTime),
            Custom("grade", FieldType.Select, options: _options),
            Custom("colors", FieldType.MultiSelect, options: _options),
            Custom("is_key_part", FieldType.Switch, required: true),
        ]);

    [Fact]
    public void Build_BuiltInFieldDefault_OnlyInCreateMode_AndPassesSchemaChecker()
    {
        var statusOptions = new[] { new FieldOption { Value = "active", Label = "启用" }, new FieldOption { Value = "disabled", Label = "停用" } };
        var fieldSet = new ObjectFieldSet(
            "basedata.unit",
            "r-1",
            [
                new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.basedata.unit.name" },
                new ObjectField
                {
                    Key = "status", Source = FieldSource.System, Type = FieldType.Select, LabelKey = "field.basedata.unit.status", Options = statusOptions,
                    DefaultValue = System.Text.Json.JsonSerializer.SerializeToElement("active"),
                },
            ]);

        var create = FormSchemaBuilder.Build(fieldSet, FormMode.Create);

        SchemaChecker.CheckFormSchema(create).ShouldBeEmpty();
        create.Fields.Single(field => field.Key == "status").DefaultValue!.Value.GetString().ShouldBe("active");
        create.Fields.Single(field => field.Key == "name").DefaultValue.ShouldBeNull();
        FormSchemaBuilder.Build(fieldSet, FormMode.Edit).Fields.ShouldAllBe(field => field.DefaultValue == null);
    }

    [Fact]
    public void Build_SystemReadOnlyFieldWithoutDefault_HiddenOnlyInCreateMode()
    {
        var fieldSet = new ObjectFieldSet(
            "basedata.user",
            "r-1",
            [
                new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.basedata.user.name" },
                new ObjectField { Key = "is_tenant_admin", Source = FieldSource.System, Type = FieldType.Switch, LabelKey = "field.basedata.user.is_tenant_admin", SystemReadOnly = true },
            ]);

        FormSchemaBuilder.Build(fieldSet, FormMode.Create).Fields.Single(field => field.Key == "is_tenant_admin").Hidden.ShouldBe(true);
        FormSchemaBuilder.Build(fieldSet, FormMode.Create).Fields.Single(field => field.Key == "name").Hidden.ShouldBeNull();
        FormSchemaBuilder.Build(fieldSet, FormMode.Edit).Fields.Single(field => field.Key == "is_tenant_admin").Hidden.ShouldBeNull();
        FormSchemaBuilder.Build(fieldSet, FormMode.View).Fields.Single(field => field.Key == "is_tenant_admin").Hidden.ShouldBeNull();
    }

    [Theory]
    [InlineData(FormMode.Create)]
    [InlineData(FormMode.Edit)]
    [InlineData(FormMode.View)]
    public void Build_PassesSchemaChecker(FormMode mode)
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, mode);

        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
        schema.Mode.ShouldBe(mode);
        schema.SchemaVersion.ShouldBe(SchemaContract.Version);
        schema.Revision.ShouldBe(_fieldSet.Revision);
        schema.FormCode.ShouldBe("basedata.material.default");
    }

    [Fact]
    public void Build_PlacesSystemFieldsThenCustomFieldsInOneGroup()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create);

        var group = schema.Groups.ShouldHaveSingleItem();
        group.TitleKey.ShouldBe(FormSchemaBuilder.DefaultGroupTitleKey);
        group.Fields.ShouldBe(_fieldSet.Fields.Select(field => field.Key).ToList());
        schema.Fields.Select(field => field.Key).ShouldBe(group.Fields);
    }

    [Fact]
    public void Build_CarriesFieldAttributes()
    {
        var fields = FormSchemaBuilder.Build(_fieldSet, FormMode.Create).Fields.ToDictionary(field => field.Key);

        fields["code"].LabelKey.ShouldBe("field.basedata.material.code");
        fields["code"].Required.ShouldBe(true);
        fields["code"].Rules!.MaxLength.ShouldBe(50);
        fields["ext.customer_part_no"].Label.ShouldBe("customer_part_no 名称");
        fields["ext.customer_part_no"].Help.ShouldBe("帮助");
        fields["ext.customer_part_no"].Required.ShouldBeNull();
        fields["ext.safety_stock"].Scale.ShouldBe(3);
        fields["ext.grade"].Options.ShouldBe(_options);
        fields.Values.ShouldAllBe(field => field.Readonly == null);
    }

    [Fact]
    public void Build_Edit_MakesImmutableFieldsReadonly()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Edit);

        schema.Fields.Where(field => field.Readonly == true).Select(field => field.Key).ShouldBe(["code"]);
    }

    [Fact]
    public void Build_View_MakesEveryFieldReadonly() =>
        FormSchemaBuilder.Build(_fieldSet, FormMode.View).Fields.ShouldAllBe(field => field.Readonly == true);

    private static ObjectField Custom(
        string code, FieldType type, bool required = false, FieldRules? rules = null, int? scale = null, IReadOnlyList<FieldOption>? options = null) => new()
        {
            Key = CustomFields.KeyOf(code),
            Source = FieldSource.Custom,
            Type = type,
            Label = code + " 名称",
            Help = "帮助",
            Required = required,
            Rules = rules,
            Scale = scale,
            Options = options,
        };
}
