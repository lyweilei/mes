using BuildingBlocks.Errors;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Schemas;
using static Platform.Kernel.Metadata.UnitTests.FieldDefinitionTests;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.UnitTests;

/// <summary>自定义字段定义的校验：产出的定义必须能被契约检查器接受（契约 §3.4 §4.3）。</summary>
public class CustomFieldValidatorTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("customer_part_no")]
    [InlineData("x1")]
    [InlineData("abcdefghijabcdefghijabcdefghijabcdefghij")]
    public void ValidateCode_WithContractFormat_Passes(string code)
    {
        CustomFieldValidator.ValidateCode(code).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("CustomerPartNo")]
    [InlineData("1abc")]
    [InlineData("_abc")]
    [InlineData("customer-part")]
    [InlineData("ext.customer")]
    [InlineData("abcdefghijabcdefghijabcdefghijabcdefghijk")]
    public void ValidateCode_OutsideContractFormat_ReturnsPattern(string code)
    {
        CustomFieldValidator.ValidateCode(code).ShouldHaveSingleItem().Code.ShouldBe("validation.pattern");
    }

    [Theory]
    [InlineData(FieldType.Text)]
    [InlineData(FieldType.Textarea)]
    [InlineData(FieldType.Integer)]
    [InlineData(FieldType.Decimal)]
    [InlineData(FieldType.Date)]
    [InlineData(FieldType.DateTime)]
    [InlineData(FieldType.Switch)]
    public void ValidateSpec_PlainTypesWithNameOnly_Pass(FieldType type)
    {
        CustomFieldValidator.ValidateSpec(type, Spec()).ShouldBeEmpty();
    }

    [Fact]
    public void ValidateSpec_NameTooLong_ReturnsMaxLength()
    {
        var errors = CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Name = new string('字', 51) });

        var error = errors.ShouldHaveSingleItem();
        error.ShouldBe(error with { Field = "name", Code = "validation.max_length" });
        error.Args.ShouldNotBeNull()["max"].ShouldBe(50);
    }

    [Fact]
    public void ValidateSpec_NameLength_CountsCodePoints()
    {
        // 50 个生僻字（每个 2 个 UTF-16 码元）不超长
        CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Name = string.Concat(Enumerable.Repeat("𠀀", 50)) }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(FieldType.Select)]
    [InlineData(FieldType.MultiSelect)]
    public void ValidateSpec_OptionTypeWithoutOptions_ReturnsRequired(FieldType type)
    {
        CustomFieldValidator.ValidateSpec(type, Spec()).ShouldHaveSingleItem().ShouldBe(FieldError.Validation("options", "validation.required"));
    }

    [Fact]
    public void ValidateSpec_OptionsOnNonOptionType_ReturnsRequestInvalid()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Options = [Option("a")] })
            .ShouldHaveSingleItem().ShouldBe(FieldError.FromCode("options", CommonErrors.RequestInvalid));
    }

    [Fact]
    public void ValidateSpec_BadOptions_ReportEachProblemWithPath()
    {
        var errors = CustomFieldValidator.ValidateSpec(FieldType.Select, Spec() with
        {
            Options =
            [
                Option("a"),
                Option("a"),
                new FieldOption { Value = "Bad Value", Label = "x" },
                new FieldOption { Value = "c" },
                new FieldOption { Value = "d", Label = "D", LabelKey = "enum.x" },
            ],
        });

        errors.Select(error => (error.Field, error.Code)).ShouldBe(
        [
            ("options[1].value", CommonErrors.CodeDuplicated.Code),
            ("options[2].value", "validation.pattern"),
            ("options[3].label", "validation.required"),
            ("options[4].labelKey", CommonErrors.RequestInvalid.Code),
        ]);
    }

    [Theory]
    [InlineData(-1, "validation.min")]
    [InlineData(7, "validation.max")]
    public void ValidateSpec_DecimalScaleOutOfRange_ReturnsBound(int scale, string code)
    {
        CustomFieldValidator.ValidateSpec(FieldType.Decimal, Spec() with { Scale = scale }).ShouldHaveSingleItem().Code.ShouldBe(code);
    }

    [Fact]
    public void ValidateSpec_ScaleOnInteger_ReturnsRequestInvalid()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Integer, Spec() with { Scale = 2 }).ShouldHaveSingleItem().Field.ShouldBe("scale");
    }

    [Theory]
    [MemberData(nameof(InapplicableRules))]
    public void ValidateSpec_RuleNotApplicableToType_ReturnsRequestInvalid(FieldType type, FieldRules rules)
    {
        CustomFieldValidator.ValidateSpec(type, Spec() with { Rules = rules })
            .ShouldHaveSingleItem().ShouldBe(FieldError.FromCode("rules", CommonErrors.RequestInvalid));
    }

    public static TheoryData<FieldType, FieldRules> InapplicableRules() => new()
    {
        { FieldType.Integer, new FieldRules { MaxLength = 10 } },
        { FieldType.Text, new FieldRules { Min = "0" } },
        { FieldType.Textarea, new FieldRules { Pattern = "a+" } },
        { FieldType.Switch, new FieldRules { Max = "1" } },
    };

    [Fact]
    public void ValidateSpec_ApplicableRules_Pass()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Rules = new FieldRules { MinLength = 2, MaxLength = 20, Pattern = "[A-Z]{2}-\\d+" } }).ShouldBeEmpty();
        CustomFieldValidator.ValidateSpec(FieldType.Integer, Spec() with { Rules = new FieldRules { Min = "-5", Max = "100" } }).ShouldBeEmpty();
        CustomFieldValidator.ValidateSpec(FieldType.Decimal, Spec() with { Scale = 2, Rules = new FieldRules { Min = "0", Max = "99999.5" } }).ShouldBeEmpty();
    }

    [Fact]
    public void ValidateSpec_LengthBoundsInverted_ReturnsMaxOnMinLength()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Rules = new FieldRules { MinLength = 10, MaxLength = 5 } })
            .ShouldHaveSingleItem().Field.ShouldBe("rules.minLength");
    }

    [Theory]
    [InlineData(FieldType.Integer, "1.5", "validation.integer")]
    [InlineData(FieldType.Integer, "9007199254740992", "validation.integer")]
    [InlineData(FieldType.Integer, "abc", "validation.integer")]
    [InlineData(FieldType.Decimal, "1e5", "validation.decimal")]
    [InlineData(FieldType.Decimal, "1.1234567", "validation.decimal")]
    public void ValidateSpec_MalformedRangeBound_ReturnsTypeError(FieldType type, string bound, string code)
    {
        CustomFieldValidator.ValidateSpec(type, Spec() with { Rules = new FieldRules { Min = bound } })
            .ShouldHaveSingleItem().ShouldBe(FieldError.Validation("rules.min", code));
    }

    [Fact]
    public void ValidateSpec_DecimalBoundBeyondScale_ReturnsDecimal()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Decimal, Spec() with { Scale = 1, Rules = new FieldRules { Max = "1.25" } })
            .ShouldHaveSingleItem().Field.ShouldBe("rules.max");
    }

    [Fact]
    public void ValidateSpec_RangeBoundsInverted_ReturnsMaxOnMin()
    {
        CustomFieldValidator.ValidateSpec(FieldType.Decimal, Spec() with { Rules = new FieldRules { Min = "10", Max = "9.5" } })
            .ShouldHaveSingleItem().Field.ShouldBe("rules.min");
    }

    [Theory]
    [InlineData("(")]
    [InlineData("")]
    [InlineData("[a-")]
    public void ValidateSpec_InvalidEcmaScriptPattern_ReturnsPattern(string pattern)
    {
        CustomFieldValidator.ValidateSpec(FieldType.Text, Spec() with { Rules = new FieldRules { Pattern = pattern } })
            .ShouldHaveSingleItem().ShouldBe(FieldError.Validation("rules.pattern", "validation.pattern"));
    }
}
