using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Schemas;

using static Platform.Kernel.UnitTests.Forms.FormValueValidatorTests;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>保存时的服务端校验（契约 §4.3、§6.2）。</summary>
public class FormSubmissionTests
{
    private static readonly IReadOnlyList<FieldOption> _options =
        [new FieldOption { Value = "a", Label = "A" }, new FieldOption { Value = "old", Label = "旧", Disabled = true }];

    private static readonly FormSchema _edit = Schema(
        Field(FieldType.Text, "code", required: true) with { Readonly = true },
        Field(FieldType.Text, "name", required: true, rules: new FieldRules { MaxLength = 4 }),
        Field(FieldType.Switch, "enabled"),
        Field(FieldType.Integer, "ext.days", FieldSource.Custom, rules: new FieldRules { Min = "1" }),
        Field(FieldType.Select, "ext.grade", FieldSource.Custom) with { Options = _options },
        Field(FieldType.Decimal, "ext.price", FieldSource.Custom) with { Type = FieldType.Formula, Formula = new FormulaOptions { ResultType = FieldType.Decimal } });

    private static readonly Dictionary<string, System.Text.Json.JsonElement> _previous =
        Values("""{"code":"M-1","name":"旧名","ext":{"days":3,"grade":"old"}}""");

    [Fact]
    public void Create_ReadonlyFieldWithBuiltInDefault_AcceptsOnlyTheDefault()
    {
        var schema = Schema(
            Field(FieldType.Text, "name", required: true),
            Field(FieldType.Select, "status") with { Readonly = true, Options = _options, DefaultValue = System.Text.Json.JsonSerializer.SerializeToElement("a") });

        FormSubmission.Validate(schema, Values("""{"name":"x","status":"a"}""")).IsSuccess.ShouldBeTrue();
        FormSubmission.Validate(schema, Values("""{"name":"x"}""")).IsSuccess.ShouldBeTrue();
        FormSubmission.Validate(schema, Values("""{"name":"x","status":"old"}""")).IsFailure.ShouldBeTrue();

        // 修改时只读字段仍须与原值相同，默认值不放行
        FormSubmission.Validate(schema, Values("""{"name":"x","status":"a"}"""), Values("""{"name":"x","status":"old"}""")).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Valid_ReturnsOk() =>
        FormSubmission.Validate(_edit, Values("""{"code":"M-1","name":"新名","enabled":true,"ext":{"days":5,"grade":"a"}}"""), _previous)
            .IsSuccess.ShouldBeTrue();

    [Fact]
    public void Edit_UnsubmittedFieldsAreValidatedWithPreviousValues()
    {
        // 未提交 ≠ 清空：name / code / ext.grade 按原值参与校验，原有的停用选项可以保留
        FormSubmission.Validate(_edit, Values("""{"ext":{"days":5}}"""), _previous).IsSuccess.ShouldBeTrue();

        // 原值本身不满足新规则时同样报错（与前端提交全部字段时的结果一致）
        var stale = Values("""{"code":"M-1","name":"很长的旧名字","ext":{}}""");
        FieldErrors(FormSubmission.Validate(_edit, Values("""{"ext":{}}"""), stale)).ShouldBe(["name:validation.max_length"]);
    }

    [Fact]
    public void Create_MissingRequiredFields_AreReportedTogether()
    {
        var result = FormSubmission.Validate(_edit with { Mode = FormMode.Create }, Values("""{"name":"12345","ext":{"days":0,"grade":"old"}}"""));

        FieldErrors(result).ShouldBe(["code:validation.required", "name:validation.max_length", "ext.days:validation.min", "ext.grade:validation.option_invalid"]);
    }

    [Fact]
    public void NullClearsValue()
    {
        var result = FormSubmission.Validate(_edit, Values("""{"name":null}"""), _previous);

        FieldErrors(result).ShouldBe(["name:validation.required"]);
    }

    [Theory]
    [InlineData("""{"spec":"x"}""", "spec")]
    [InlineData("""{"ext":{"unknown":"x"}}""", "ext.unknown")]
    [InlineData("""{"days":1}""", "days")] // 自定义字段只能在 ext 下
    [InlineData("""{"ext":{"price":"1.5"}}""", "ext.price")] // 计算字段不接受提交的值
    [InlineData("""{"code":"M-2"}""", "code")] // 只读字段被修改
    [InlineData("""{"code":null}""", "code")]
    public void Rejected_ReturnsFieldReadonly(string json, string field)
    {
        var result = FormSubmission.Validate(_edit, Values(json), _previous);

        result.Error.Code.ShouldBe(PermErrors.FieldReadonly);
        result.Error.Args["field"].ShouldBe(field);
    }

    [Fact]
    public void ReadonlyField_UnchangedValueOrFormulaNull_IsAccepted() =>
        FormSubmission.Validate(_edit, Values("""{"code":"M-1","ext":{"price":null}}"""), _previous).IsSuccess.ShouldBeTrue();

    [Theory]
    [InlineData("""{"name":1}""")]
    [InlineData("""{"enabled":"true"}""")]
    [InlineData("""{"ext":[]}""")]
    public void WrongJsonShape_ReturnsRequestInvalid(string json) =>
        FormSubmission.Validate(_edit, Values(json), _previous).Error.Code.ShouldBe(CommonErrors.RequestInvalid);

    [Fact]
    public void TypeErrorsCoveredByContract_AreFieldErrors() =>
        FieldErrors(FormSubmission.Validate(_edit, Values("""{"ext":{"days":"5"}}"""), _previous)).ShouldBe(["ext.days:validation.integer"]);

    private static List<string> FieldErrors(Result result)
    {
        result.Error.Code.ShouldBe(CommonErrors.ValidationFailed);
        return [.. result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}")];
    }
}
