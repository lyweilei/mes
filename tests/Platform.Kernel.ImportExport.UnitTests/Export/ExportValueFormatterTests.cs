using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Export;

/// <summary>导出单元格的显示文本（契约 §7.5、ADR 0016 #7）。</summary>
public class ExportValueFormatterTests
{
    private static readonly ExportValueFormatter _formatter = new(TestData.Texts, TestData.Shanghai);

    private static readonly ListSchema _schema = TestData.MaterialList;

    private static readonly RecordData _row = TestData.Json<RecordData>("""
        {
          "id": "01939c5e-7c1a-7b3e-9a40-6f1e2d3c4b5a",
          "values": {
            "code": "0012",
            "spec": null,
            "categoryId": "01939c5e-0000-7000-8000-000000000101",
            "uomId": "01939c5e-0000-7000-8000-000000000201",
            "materialType": "purchased",
            "status": "retired",
            "createdAt": "2026-12-09T00:30:00Z",
            "ext": {
              "customer_part_no": "=HYPERLINK(\"x\")",
              "safety_stock": "12.500000",
              "first_supply_date": "2026-12-01",
              "colors": ["red", "blue", "white"],
              "is_key_part": true,
              "unit_weight_kg": "0.25",
              "drawings": ["01939c5e-0000-7000-8000-000000000901"]
            }
          },
          "display": {
            "categoryId": "结构件",
            "ext.drawings": ["底板.dwg", "底板.pdf"]
          }
        }
        """);

    [Theory]
    [InlineData("code", "0012")]
    [InlineData("ext.customer_part_no", "=HYPERLINK(\"x\")")]
    [InlineData("ext.first_supply_date", "2026-12-01")]
    public void Format_TextAndDate_AreVerbatim(string key, string expected)
    {
        Format(key).ShouldBe(expected);
    }

    [Fact]
    public void Format_Null_And_Missing_AreEmpty()
    {
        Format("spec").ShouldBeNull();
        Format("name").ShouldBeNull();
    }

    [Fact]
    public void Format_Decimal_UsesFieldScale()
    {
        Format("ext.safety_stock").ShouldBe("12.500");
    }

    [Fact]
    public void Format_Formula_UsesResultTypeAndScale()
    {
        Format("ext.unit_weight_kg").ShouldBe("0.250");
    }

    [Fact]
    public void Format_DateTime_IsConvertedToTimeZone()
    {
        Format("createdAt").ShouldBe("2026-12-09 08:30:00");
    }

    [Fact]
    public void Format_Select_UsesOptionLabel_AndKeepsUnknownValue()
    {
        Format("materialType").ShouldBe("外购件");
        Format("status").ShouldBe("retired");
    }

    [Fact]
    public void Format_MultiSelect_JoinsOptionLabels()
    {
        Format("ext.colors").ShouldBe("红、蓝、white");
    }

    [Fact]
    public void Format_Switch_UsesYesNoResource()
    {
        Format("ext.is_key_part").ShouldBe("是");

        var row = _row with { Values = TestData.Json<RecordData>("""{ "id": "01939c5e-7c1a-7b3e-9a40-6f1e2d3c4b5a", "values": { "ext": { "is_key_part": false } } }""").Values };
        _formatter.Format(Field("ext.is_key_part"), row).ShouldBe("否");
    }

    [Fact]
    public void Format_Reference_UsesDisplayText_AndFallsBackToId()
    {
        Format("categoryId").ShouldBe("结构件");
        Format("uomId").ShouldBe("01939c5e-0000-7000-8000-000000000201");
    }

    [Fact]
    public void Format_Attachment_JoinsFileNames()
    {
        Format("ext.drawings").ShouldBe("底板.dwg、底板.pdf");
    }

    [Fact]
    public void Format_Integer_IsDecimalText()
    {
        var field = new ListFieldSchema { Key = "ext.batch_size", Type = FieldType.Integer, Source = FieldSource.Custom, Label = "批量" };
        var row = TestData.Json<RecordData>("""{ "id": "01939c5e-7c1a-7b3e-9a40-6f1e2d3c4b5a", "values": { "ext": { "batch_size": 9007199254740991 } } }""");

        _formatter.Format(field, row).ShouldBe("9007199254740991");
    }

    [Theory]
    [InlineData("12.500000", 3, "12.500")]
    [InlineData("12", 2, "12.00")]
    [InlineData("1.5", 6, "1.500000")]
    [InlineData("-0.50", 0, "-0.5")]
    [InlineData("3.000", 0, "3")]
    [InlineData("1.23456", 2, "1.23456")]
    [InlineData("999999999999.999999", 6, "999999999999.999999")]
    [InlineData("abc", 2, "abc")]
    public void FormatDecimal_PadsOrTrimsZerosWithoutRounding(string value, int scale, string expected)
    {
        ExportValueFormatter.FormatDecimal(value, scale).ShouldBe(expected);
    }

    private static string? Format(string key) => _formatter.Format(Field(key), _row);

    private static ListFieldSchema Field(string key) => _schema.Fields.Single(field => field.Key == key);
}
