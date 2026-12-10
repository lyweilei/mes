using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Kernel.Forms;
using Platform.Kernel.Schemas;
using Platform.Kernel.UnitTests.Schemas;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>服务端值校验与前端 <c>validateField</c> 一致：逐条通过共用用例 <c>validation-cases.json</c>（契约 §4.3、§9）。</summary>
public class FormValueValidatorTests
{
    private static readonly Lazy<Dictionary<string, JsonObject>> _cases = new(() =>
        ContractSamples.ReadNode("validation-cases.json")["cases"]!.AsArray()
            .Select(item => item!.AsObject())
            .ToDictionary(item => item["name"]!.GetValue<string>(), StringComparer.Ordinal));

    public static TheoryData<string> CaseNames => [.. _cases.Value.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void SharedCase_ProducesExpectedError(string name)
    {
        var testCase = _cases.Value[name];
        var field = testCase["field"].Deserialize<FormFieldSchema>(ContractSamples.StrictOptions)!;
        var value = ToElement(testCase["value"]);
        var original = testCase.ContainsKey("original") ? ToElement(testCase["original"]) : null;

        var error = FormValueValidator.ValidateField(field, value, original);

        if (testCase["error"] is not JsonObject expected)
        {
            error.ShouldBeNull();
            return;
        }

        error.ShouldNotBeNull();
        error.Field.ShouldBe(field.Key);
        error.Code.ShouldBe(expected["code"]!.GetValue<string>());
        error.MessageKey.ShouldBe(error.Code);
        var actualArgs = error.Args is null ? null : JsonSerializer.SerializeToNode(error.Args);
        JsonNode.DeepEquals(actualArgs, expected["args"]).ShouldBeTrue($"args：{actualArgs?.ToJsonString()}");
    }

    [Fact]
    public void SharedCases_AreLoaded() => _cases.Value.Count.ShouldBeGreaterThan(50);

    [Theory]
    [InlineData("\"CP-778\\n\"")] // .NET 的 $ 能匹配末尾换行之前，JS 不能：用 \z 锚定
    [InlineData("\"\\nCP-778\"")]
    public void Pattern_DoesNotIgnoreSurroundingNewline(string json)
    {
        var field = Field(FieldType.Text, rules: new FieldRules { Pattern = "[A-Z]{2}-\\d{1,6}" });

        FormValueValidator.ValidateField(field, Json(json))!.Code.ShouldBe("validation.pattern");
    }

    [Fact]
    public void Pattern_CatastrophicBacktracking_TimesOutAsMismatch()
    {
        var field = Field(FieldType.Text, rules: new FieldRules { Pattern = "(a+)+b" });

        FormValueValidator.ValidateField(field, Json($"\"{new string('a', 5000)}c\""))!.Code.ShouldBe("validation.pattern");
    }

    [Theory]
    [InlineData("\"\\uFEFF\"", true)] // ECMAScript \s 含 BOM
    [InlineData("\"\\u0085\"", false)] // .NET 视为空白，ECMAScript 不是
    [InlineData("\"\\u2003\\u3000\"", true)]
    public void Required_UsesEcmaScriptWhiteSpace(string json, bool blank)
    {
        var error = FormValueValidator.ValidateField(Field(FieldType.Text, required: true), Json(json));

        (error?.Code == "validation.required").ShouldBe(blank);
    }

    [Theory]
    [InlineData("1.0", null)] // JS 把 1.0 读作整数 1
    [InlineData("1e2", null)]
    [InlineData("9007199254740991", null)]
    [InlineData("-9007199254740992", "validation.integer")]
    [InlineData("true", "validation.integer")]
    public void Integer_FollowsJsNumberSemantics(string json, string? code) =>
        (FormValueValidator.ValidateField(Field(FieldType.Integer), Json(json))?.Code).ShouldBe(code);

    [Theory]
    [InlineData("\"１２\"")] // 全角数字
    [InlineData("\"1\\n\"")]
    public void Decimal_AcceptsAsciiDigitsOnly(string json) =>
        FormValueValidator.ValidateField(Field(FieldType.Decimal), Json(json))!.Code.ShouldBe("validation.decimal");

    [Fact]
    public void ValidateValues_ReadsCustomFieldsUnderExtAndReportsEveryField()
    {
        var schema = Schema(
            Field(FieldType.Text, "name", required: true),
            Field(FieldType.Text, "ext.customer_part_no", FieldSource.Custom, rules: new FieldRules { MaxLength = 3 }),
            Field(FieldType.Integer, "ext.days", FieldSource.Custom));
        var values = Values("""{"name":" ","ext":{"customer_part_no":"ABCD","days":5}}""");

        var errors = FormValueValidator.ValidateValues(schema, values);

        errors.Select(error => $"{error.Field}:{error.Code}").ShouldBe(["name:validation.required", "ext.customer_part_no:validation.max_length"]);
    }

    internal static FormFieldSchema Field(
        FieldType type, string key = "f", FieldSource source = FieldSource.System, bool required = false, FieldRules? rules = null) => new()
        {
            Key = key,
            Type = type,
            Source = source,
            Label = key,
            Required = required ? true : null,
            Rules = rules,
        };

    internal static FormSchema Schema(params FormFieldSchema[] fields) => new()
    {
        SchemaVersion = SchemaContract.Version,
        ObjectCode = "test.thing",
        FormCode = "test.thing.default",
        Mode = FormMode.Create,
        Revision = "r-1",
        Columns = 2,
        Fields = fields,
        Groups = [new FormGroup { Code = "basic", Title = "基本", Fields = [.. fields.Select(field => field.Key)] }],
    };

    internal static Dictionary<string, JsonElement> Values(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static JsonElement? ToElement(JsonNode? node) =>
        node is null ? null : JsonSerializer.SerializeToElement(node);
}
