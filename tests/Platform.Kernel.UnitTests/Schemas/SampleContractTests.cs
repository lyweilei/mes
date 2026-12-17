using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Schemas;

/// <summary>契约样例与 C# 类型、检查器、运算符矩阵一致（docs/contracts/schema-contract.md §9）。</summary>
public class SampleContractTests
{
    [Theory]
    [InlineData("material.form.json", typeof(FormSchema))]
    [InlineData("bom.form.json", typeof(FormSchema))]
    [InlineData("routing.form.json", typeof(FormSchema))]
    [InlineData("process.form.json", typeof(FormSchema))]
    [InlineData("bom.record.json", typeof(RecordData))]
    [InlineData("bom.save-request.json", typeof(SaveRecordRequest))]
    [InlineData("material.list.json", typeof(ListSchema))]
    [InlineData("material.record.json", typeof(RecordData))]
    [InlineData("material.query-request.json", typeof(ListQueryRequest))]
    [InlineData("material.query-response.json", typeof(ListQueryResponse))]
    [InlineData("material.export-request.json", typeof(ExportRequest))]
    public void Sample_DeserializesStrictly_AndRoundTripsWithoutLoss(string fileName, Type type)
    {
        var model = JsonSerializer.Deserialize(ContractSamples.ReadText(fileName), type, ContractSamples.StrictOptions);

        model.ShouldNotBeNull();
        var roundTripped = JsonSerializer.SerializeToNode(model, type, SchemaJson.Options);
        JsonNode.DeepEquals(roundTripped, ContractSamples.ReadNode(fileName))
            .ShouldBeTrue($"{fileName} 往返序列化后与样例不一致：{roundTripped?.ToJsonString()}");
    }

    [Fact]
    public void ValidationProblemSample_ErrorsMatchFieldErrorType()
    {
        var errors = ContractSamples.ReadNode("material.validation-problem.json")["errors"]
            .Deserialize<IReadOnlyList<FieldError>>(ContractSamples.StrictOptions);

        errors.ShouldNotBeNull();
        errors.Count.ShouldBe(5);
        errors.Where(error => error.Code.StartsWith("validation.", StringComparison.Ordinal))
            .ShouldAllBe(error => error.MessageKey == error.Code);
        errors.Where(error => !error.Code.StartsWith("validation.", StringComparison.Ordinal))
            .ShouldAllBe(error => error.MessageKey == "error." + error.Code);
    }

    [Fact]
    public void BomValidationProblemSample_CoversThreeDetailErrorGranularities()
    {
        var errors = ContractSamples.ReadNode("bom.validation-problem.json")["errors"]
            .Deserialize<IReadOnlyList<FieldError>>(ContractSamples.StrictOptions);

        errors.ShouldNotBeNull();
        errors.Select(error => error.Field).ShouldBe(["lines[0].qty", "lines[1].ext.position_no", "lines[2]", "lines"]);
        errors.ShouldAllBe(error => error.MessageKey == error.Code);
    }

    [Theory]
    [InlineData("material.form.json")]
    [InlineData("bom.form.json")]
    [InlineData("routing.form.json")]
    [InlineData("process.form.json")]
    public void FormSample_PassesChecker(string fileName) =>
        SchemaChecker.CheckFormSchema(ContractSamples.Read<FormSchema>(fileName)).ShouldBeEmpty();

    [Fact]
    public void ListSample_PassesChecker() =>
        SchemaChecker.CheckListSchema(ContractSamples.MaterialList).ShouldBeEmpty();

    [Fact]
    public void QueryRequestSample_PassesCheckerAgainstListSample() =>
        SchemaChecker.CheckListQuery(
                ContractSamples.MaterialList, ContractSamples.Read<ListQueryRequest>("material.query-request.json"))
            .ShouldBeEmpty();

    [Fact]
    public void ExportRequestSample_PassesCheckerAgainstListSample() =>
        SchemaChecker.CheckExport(ContractSamples.MaterialList, ContractSamples.Read<ExportRequest>("material.export-request.json"))
            .ShouldBeEmpty();

    [Fact]
    public void MaterialFormSample_CoversEveryFieldType()
    {
        var types = ContractSamples.MaterialForm.Fields.Select(field => field.Type).ToHashSet();

        types.ShouldBe(Enum.GetValues<FieldType>(), ignoreOrder: true);
    }

    [Fact]
    public void OperatorMatrix_MatchesSharedFixture()
    {
        var fixture = ContractSamples.Read<Dictionary<string, string[]>>("filter-operators.json");

        var matrix = FilterOperatorMatrix.ByType.ToDictionary(
            pair => Name(pair.Key),
            pair => pair.Value.Select(op => Name(op)).ToArray());

        matrix.Keys.ShouldBe(fixture.Keys, ignoreOrder: true);
        foreach (var (type, operators) in fixture)
        {
            matrix[type].ShouldBe(operators, $"类型 {type} 的运算符（含顺序）与 filter-operators.json 不一致");
        }
    }

    [Fact]
    public void OperatorMatrix_CoversEveryTypeExceptFormula() =>
        FilterOperatorMatrix.ByType.Keys.ShouldBe(
            Enum.GetValues<FieldType>().Where(type => type != FieldType.Formula), ignoreOrder: true);

    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonSerializer.Serialize(value, SchemaJson.Options).Trim('"');
}
