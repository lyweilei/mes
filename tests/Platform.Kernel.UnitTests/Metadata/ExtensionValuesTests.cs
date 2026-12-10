using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Metadata;

public class ExtensionValuesTests
{
    private static readonly ObjectFieldSet _fields = new(
        "basedata.material",
        "r-1",
        [
            new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text },
            Custom("customer_part_no", FieldType.Text),
            Custom("shelf_life_days", FieldType.Integer),
            Custom("safety_stock", FieldType.Decimal),
            Custom("colors", FieldType.MultiSelect),
            Custom("is_key_part", FieldType.Switch),
            Custom("total", FieldType.Formula),
        ]);

    [Fact]
    public void Visible_ReturnsOnlyActiveCustomFieldsInFieldOrder()
    {
        var stored = JsonNode.Parse("""{"shelf_life_days":365,"deleted_field":"x","customer_part_no":"CP-1"}""")!.AsObject();

        ExtensionValues.Visible(stored, _fields).ToJsonString().ShouldBe("""{"customer_part_no":"CP-1","shelf_life_days":365}""");
    }

    [Fact]
    public void Merge_SetsAndClearsSubmittedKeysAndKeepsOthers()
    {
        var stored = JsonNode.Parse("""{"customer_part_no":"CP-1","shelf_life_days":365,"deleted_field":"x"}""")!.AsObject();

        var merged = ExtensionValues.Merge(stored, Json("""{"customer_part_no":null,"colors":["red"],"is_key_part":true,"safety_stock":"1.5"}"""), _fields);

        merged.Value.ToJsonString().ShouldBe("""{"shelf_life_days":365,"deleted_field":"x","colors":["red"],"is_key_part":true,"safety_stock":"1.5"}""");
        stored.ToJsonString().ShouldBe("""{"customer_part_no":"CP-1","shelf_life_days":365,"deleted_field":"x"}""", "原对象不变");
    }

    [Theory]
    [InlineData("""{"deleted_field":"y"}""", "ext.deleted_field")]
    [InlineData("""{"code":"y"}""", "ext.code")]
    [InlineData("""{"total":"1"}""", "ext.total")]
    public void Merge_UnknownDeletedOrFormulaField_ReturnsFieldReadonly(string submitted, string field)
    {
        var result = ExtensionValues.Merge([], Json(submitted), _fields);

        result.Error.Code.ShouldBe(PermErrors.FieldReadonly);
        result.Error.Args["field"].ShouldBe(field);
    }

    [Theory]
    [InlineData("""{"shelf_life_days":"365"}""")]
    [InlineData("""{"shelf_life_days":1.5}""")]
    [InlineData("""{"safety_stock":1.5}""")]
    [InlineData("""{"customer_part_no":1}""")]
    [InlineData("""{"colors":"red"}""")]
    [InlineData("""{"colors":[1]}""")]
    [InlineData("""{"is_key_part":"true"}""")]
    [InlineData("""[]""")]
    public void Merge_WrongJsonShape_ReturnsRequestInvalid(string submitted)
    {
        ExtensionValues.Merge([], Json(submitted), _fields).Error.Code.ShouldBe(CommonErrors.RequestInvalid);
    }

    private static ObjectField Custom(string code, FieldType type) =>
        new() { Key = CustomFields.KeyOf(code), Source = FieldSource.Custom, Type = type };

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
