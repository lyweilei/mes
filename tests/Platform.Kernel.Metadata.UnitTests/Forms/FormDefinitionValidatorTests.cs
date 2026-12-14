using System.Text.Json;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Metadata.Forms;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.UnitTests.Forms;

/// <summary>表单设计内容校验（BE-111）。</summary>
public class FormDefinitionValidatorTests
{
    private static readonly ObjectFieldSet _fieldSet = new(
        "basedata.material",
        "r-1",
        [
            new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.code", Required = true },
            new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text, LabelKey = "field.name", Required = true, Rules = new FieldRules { MaxLength = 5 } },
            new ObjectField { Key = "ext.level", Source = FieldSource.Custom, Type = FieldType.Select, Label = "等级", Options = [new FieldOption { Value = "a", Label = "A" }] },
            new ObjectField { Key = "ext.total", Source = FieldSource.Custom, Type = FieldType.Formula, Label = "合计" },
        ]);

    private static SaveFormDefinitionRequest Valid() => new()
    {
        Name = "工艺员表单",
        Columns = 2,
        Groups =
        [
            new FormLayoutGroup { Code = "basic", Title = "基本信息", Fields = [Field("code"), Field("name", span: 2)] },
            new FormLayoutGroup { Code = "more", Title = "更多", Columns = 3, Fields = [Field("ext.level", span: 3), Field("ext.total")] },
        ],
    };

    private static FormLayoutField Field(string key, bool? hidden = null, int? span = null, JsonElement? defaultValue = null) =>
        new() { Key = key, Hidden = hidden, Span = span, DefaultValue = defaultValue };

    private static string[] Errors(SaveFormDefinitionRequest request) =>
        [.. FormDefinitionValidator.Validate(request, _fieldSet).Select(error => $"{error.Field}:{error.Code}")];

    [Fact]
    public void Valid_Passes() => Errors(Valid()).ShouldBeEmpty();

    [Fact]
    public void Details_Valid_Passes() =>
        Errors(Valid() with { Details = [new FormLayoutDetail { Key = "lines", Columns = [new FormLayoutDetailColumn { Key = "qty", Width = 100 }, new FormLayoutDetailColumn { Key = "ext.position", Hidden = true }] }] })
            .ShouldBeEmpty();

    [Fact]
    public void Details_StructureErrors_AreReportedWithPaths() =>
        Errors(Valid() with
        {
            Details =
            [
                new FormLayoutDetail { Key = "Bad_Key", Columns = [] },
                new FormLayoutDetail { Key = "lines", Columns = [new FormLayoutDetailColumn { Key = "qty", Width = 0 }, new FormLayoutDetailColumn { Key = "qty" }] },
                new FormLayoutDetail { Key = "lines", Columns = [] },
            ],
        }).ShouldBe(["details[0].key:validation.pattern", "details[1].columns[0].width:validation.min", "details[1].columns[1].key:validation.option_invalid", "details[2].key:validation.option_invalid"]);

    [Fact]
    public void NameAndColumns_AreChecked()
    {
        Errors(Valid() with { Name = " ", Columns = 5 }).ShouldBe(["name:validation.required", "columns:validation.max"]);
        Errors(Valid() with { Name = new string('名', 51), Columns = 0 }).ShouldBe(["name:validation.max_length", "columns:validation.min"]);
        Errors(Valid() with { Columns = null }).ShouldBe(["columns:validation.required"]);
    }

    [Fact]
    public void Groups_AreRequiredAndBounded()
    {
        Errors(Valid() with { Groups = null }).ShouldBe(["groups:validation.required"]);
        Errors(Valid() with { Groups = [] }).ShouldBe(["groups:validation.required"]);
        Errors(Valid() with { Groups = [.. Enumerable.Range(0, 21).Select(index => new FormLayoutGroup { Code = "g" + index, Title = "t", Fields = [Field("code")] })] })
            .ShouldBe(["groups:validation.max"]);
    }

    [Fact]
    public void GroupCodeTitleAndFields_AreChecked()
    {
        var request = Valid() with
        {
            Groups =
            [
                new FormLayoutGroup { Code = "Bad-Code", Title = "", Fields = [] },
                new FormLayoutGroup { Code = "ok", Title = "好", Fields = [Field("code")] },
                new FormLayoutGroup { Code = "ok", Title = "重复", Fields = [Field("name")] },
            ],
        };

        Errors(request).ShouldBe(["groups[0].code:validation.pattern", "groups[0].title:validation.required", "groups[0].fields:validation.required", "groups[2].code:validation.option_invalid"]);
    }

    [Fact]
    public void Fields_MustExistAndBePlacedOnce()
    {
        var request = Valid() with
        {
            Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [Field("code"), Field("nope"), Field("code")] }],
        };

        Errors(request).ShouldBe(["groups[0].fields[1].key:validation.option_invalid", "groups[0].fields[2].key:validation.option_invalid"]);
    }

    [Fact]
    public void Span_MustFitGroupColumns()
    {
        var request = Valid() with
        {
            Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Columns = 2, Fields = [Field("code", span: 3), Field("name", span: 0)] }],
        };

        Errors(request).ShouldBe(["groups[0].fields[0].span:validation.max", "groups[0].fields[1].span:validation.min"]);
    }

    [Fact]
    public void RequiredFieldHidden_NeedsDefaultValue()
    {
        FormDefinitionValidator.Validate(GroupOf(Field("code", hidden: true)), _fieldSet).Select(error => error.Field)
            .ShouldBe(["groups[0].fields[0].defaultValue"]);
        Errors(GroupOf(Field("code", hidden: true, defaultValue: JsonSerializer.SerializeToElement("AUTO")))).ShouldBeEmpty();
        Errors(GroupOf(Field("ext.level", hidden: true))).ShouldBeEmpty(); // 非必填的隐藏字段不需要默认值
    }

    [Fact]
    public void DefaultValue_IsValidatedAgainstFieldRules()
    {
        Errors(GroupOf(Field("name", defaultValue: JsonSerializer.SerializeToElement("太长了的名称")))).ShouldBe(["groups[0].fields[0].defaultValue:validation.max_length"]);
        Errors(GroupOf(Field("ext.level", defaultValue: JsonSerializer.SerializeToElement("zzz")))).ShouldBe(["groups[0].fields[0].defaultValue:validation.option_invalid"]);
        Errors(GroupOf(Field("ext.level", defaultValue: JsonSerializer.SerializeToElement("a")))).ShouldBeEmpty();
        Errors(GroupOf(Field("name", defaultValue: JsonSerializer.SerializeToElement("   ")))).ShouldBe(["groups[0].fields[0].defaultValue:validation.required"]);
        Errors(GroupOf(Field("ext.total", defaultValue: JsonSerializer.SerializeToElement("1")))).ShouldBe(["groups[0].fields[0].defaultValue:validation.option_invalid"]);
    }

    [Fact]
    public void TooManyRoles_IsRejected() =>
        Errors(Valid() with { RoleIds = [.. Enumerable.Range(0, 51).Select(_ => Guid.CreateVersion7())] }).ShouldBe(["roleIds:validation.max"]);

    private static SaveFormDefinitionRequest GroupOf(FormLayoutField field) =>
        Valid() with { Groups = [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [field] }] };
}

/// <summary>为用户选定表单（BE-111）：角色命中 → 最早创建；否则默认；否则内置。</summary>
public class FormSelectorTests
{
    private static readonly Guid _roleA = Guid.CreateVersion7();
    private static readonly Guid _roleB = Guid.CreateVersion7();

    private static FormDefinition Form(string name, bool isDefault = false, params Guid[] roles) =>
        FormDefinition.Create("basedata.material", name, isDefault, roles, 2, [new FormLayoutGroup { Code = "a", Title = "甲", Fields = [new FormLayoutField { Key = "code" }] }], [], DateTimeOffset.UnixEpoch, Guid.Empty);

    [Fact]
    public void NoForms_ReturnsNull() => FormSelector.Select([], new HashSet<Guid> { _roleA }).ShouldBeNull();

    [Fact]
    public void RoleMatch_WinsOverDefault()
    {
        var byRole = Form("角色", false, _roleA);
        var fallback = Form("默认", true);

        FormSelector.Select([fallback, byRole], new HashSet<Guid> { _roleA }).ShouldBe(byRole);
    }

    [Fact]
    public void MultipleMatches_TakeEarliestCreated()
    {
        var first = Form("先", false, _roleA);
        var second = Form("后", false, _roleB);

        FormSelector.Select([first, second], new HashSet<Guid> { _roleA, _roleB }).ShouldBe(first);
    }

    [Fact]
    public void NoMatch_FallsBackToDefaultThenNull()
    {
        var other = Form("别人的", false, _roleB);
        var fallback = Form("默认", true);

        FormSelector.Select([other, fallback], new HashSet<Guid> { _roleA }).ShouldBe(fallback);
        FormSelector.Select([other], new HashSet<Guid> { _roleA }).ShouldBeNull();
    }

    [Fact]
    public void ToLayout_CarriesFormCodeAndRevisionSuffix()
    {
        var layout = Form("甲").ToLayout();

        layout.FormCode.ShouldStartWith("basedata.material.");
        layout.RevisionSuffix.ShouldStartWith(".f");
        layout.Columns.ShouldBe(2);
    }
}
