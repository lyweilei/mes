using System.Text.Json;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>表单设计（BE-111）应用到字段清单后的表单 Schema 符合契约（§4.2：每个字段恰好属于一个分组）。</summary>
public class FormSchemaBuilderLayoutTests
{
    private static readonly ObjectFieldSet _fieldSet = new(
        "basedata.material",
        "r-1",
        [
            new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.code", Required = true, Immutable = true },
            new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.name", Required = true },
            new ObjectField { Key = "spec", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.spec" },
            new ObjectField { Key = "ext.remark", Source = FieldSource.Custom, Type = FieldType.Textarea, Label = "备注" },
        ]);

    private static FormLayout Layout(params FormLayoutGroup[] groups) => new()
    {
        FormCode = "basedata.material.abc",
        RevisionSuffix = ".fabc1",
        Columns = 2,
        Groups = groups,
    };

    private static FormLayoutGroup Group(string code, string title, int? columns, params FormLayoutField[] fields) =>
        new() { Code = code, Title = title, Columns = columns, Fields = fields };

    private static FormLayoutField At(string key, bool? hidden = null, bool? readOnly = null, int? span = null, JsonElement? defaultValue = null) =>
        new() { Key = key, Hidden = hidden, Readonly = readOnly, Span = span, DefaultValue = defaultValue };

    [Theory]
    [InlineData(FormMode.Create)]
    [InlineData(FormMode.Edit)]
    [InlineData(FormMode.View)]
    public void Build_WithLayout_PassesSchemaChecker(FormMode mode)
    {
        var layout = Layout(
            Group("basic", "基本信息", 3, At("name", span: 2), At("code")),
            Group("plan", "计划信息", null, At("ext.remark", span: 5), At("spec", hidden: false)));

        var schema = FormSchemaBuilder.Build(_fieldSet, mode, layout);

        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
        schema.FormCode.ShouldBe("basedata.material.abc");
        schema.Revision.ShouldBe("r-1.fabc1");
        schema.Columns.ShouldBe(2);
    }

    [Fact]
    public void Build_WithLayout_FollowsGroupAndFieldOrder()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout(
            Group("a", "甲", 3, At("spec"), At("name")),
            Group("b", "乙", null, At("code"), At("ext.remark"))));

        schema.Groups.Select(group => (group.Code, group.Title, group.Columns)).ShouldBe([("a", "甲", (int?)3), ("b", "乙", null)]);
        schema.Groups[0].Fields.ShouldBe(["spec", "name"]);
        schema.Groups[1].Fields.ShouldBe(["code", "ext.remark"]);
        schema.Groups.ShouldAllBe(group => group.TitleKey == null);
    }

    [Fact]
    public void Build_WithLayout_ClampsSpanToGroupColumns()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout(
            Group("a", "甲", 2, At("name", span: 4), At("code", span: 1)),
            Group("b", "乙", 1, At("spec", span: 2), At("ext.remark"))));

        var fields = schema.Fields.ToDictionary(field => field.Key);
        fields["name"].Span.ShouldBe(2);
        fields["code"].Span.ShouldBeNull();
        fields["spec"].Span.ShouldBeNull();
    }

    [Fact]
    public void Build_WithLayout_AppendsUnplacedFieldsToLastGroup()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout(
            Group("a", "甲", null, At("name")),
            Group("b", "乙", null, At("code"))));

        schema.Groups[0].Fields.ShouldBe(["name"]);
        schema.Groups[1].Fields.ShouldBe(["code", "spec", "ext.remark"]);
    }

    [Fact]
    public void Build_WithLayout_IgnoresUnknownAndRepeatedFieldsAndDropsEmptyGroups()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout(
            Group("gone", "没了", null, At("deleted_field")),
            Group("a", "甲", null, At("name"), At("name"), At("code"))));

        schema.Groups.Select(group => group.Code).ShouldBe(["a"]);
        schema.Groups[0].Fields.ShouldBe(["name", "code", "spec", "ext.remark"]);
        schema.Fields.Count.ShouldBe(4);
    }

    [Fact]
    public void Build_WithLayoutOverFewerFields_OmitsPermissionHiddenFields()
    {
        var visible = _fieldSet with { Fields = [.. _fieldSet.Fields.Where(field => field.Key != "spec")] };

        var schema = FormSchemaBuilder.Build(visible, FormMode.Create, Layout(Group("a", "甲", null, At("spec"), At("name"))));

        schema.Fields.Select(field => field.Key).ShouldNotContain("spec");
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
    }

    [Fact]
    public void Build_WithLayout_HiddenFieldStaysInSchemaButFlagged()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Edit, Layout(Group("a", "甲", null, At("name"), At("spec", hidden: true))));

        schema.Fields.Single(field => field.Key == "spec").Hidden.ShouldBe(true);
        schema.Groups[0].Fields.ShouldContain("spec");
        schema.Fields.Single(field => field.Key == "name").Hidden.ShouldBeNull();
    }

    [Fact]
    public void Build_WithLayout_ReadonlyAppliesOnlyToEdit()
    {
        var layout = Layout(Group("a", "甲", null, At("name", readOnly: true), At("spec")));

        FormSchemaBuilder.Build(_fieldSet, FormMode.Edit, layout).Fields.Where(field => field.Readonly == true).Select(field => field.Key)
            .ShouldBe(["name", "code"], ignoreOrder: true);
        FormSchemaBuilder.Build(_fieldSet, FormMode.Create, layout).Fields.ShouldAllBe(field => field.Readonly == null);
    }

    [Fact]
    public void Build_WithLayout_DefaultValueOnlyInCreateMode()
    {
        var layout = Layout(Group("a", "甲", null, At("name"), At("spec", defaultValue: JsonSerializer.SerializeToElement("规格A"))));

        FormSchemaBuilder.Build(_fieldSet, FormMode.Create, layout).Fields.Single(field => field.Key == "spec").DefaultValue!.Value.GetString().ShouldBe("规格A");
        FormSchemaBuilder.Build(_fieldSet, FormMode.Edit, layout).Fields.ShouldAllBe(field => field.DefaultValue == null);
        FormSchemaBuilder.Build(_fieldSet, FormMode.View, layout).Fields.ShouldAllBe(field => field.DefaultValue == null);
    }

    [Fact]
    public void Build_WithLayout_LayoutDefaultWinsOverBuiltInDefault_AndBuiltInFillsTheRest()
    {
        var fieldSet = _fieldSet with
        {
            Fields =
            [
                .. _fieldSet.Fields.Select(field => field.Key switch
                {
                    "name" => field with { DefaultValue = JsonSerializer.SerializeToElement("内置名") },
                    "spec" => field with { DefaultValue = JsonSerializer.SerializeToElement("内置规格") },
                    _ => field,
                }),
            ],
        };
        var layout = Layout(Group("a", "甲", null, At("name"), At("spec", defaultValue: JsonSerializer.SerializeToElement("布局规格"))));

        var fields = FormSchemaBuilder.Build(fieldSet, FormMode.Create, layout).Fields;

        fields.Single(field => field.Key == "name").DefaultValue!.Value.GetString().ShouldBe("内置名");
        fields.Single(field => field.Key == "spec").DefaultValue!.Value.GetString().ShouldBe("布局规格");
    }

    [Fact]
    public void Build_WithEmptyGroupTitle_FallsBackToDefaultTitleKey()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout(Group("basic", "", null, At("name"))));

        schema.Groups[0].Title.ShouldBeNull();
        schema.Groups[0].TitleKey.ShouldBe(FormSchemaBuilder.DefaultGroupTitleKey);
    }

    [Fact]
    public void Build_WithLayoutAndNoGroups_StillPlacesEveryField()
    {
        var schema = FormSchemaBuilder.Build(_fieldSet, FormMode.Create, Layout());

        schema.Groups.ShouldHaveSingleItem().Fields.Count.ShouldBe(4);
        SchemaChecker.CheckFormSchema(schema).ShouldBeEmpty();
    }
}
