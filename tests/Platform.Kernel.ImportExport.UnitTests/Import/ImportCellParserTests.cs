using System.Text.Json;
using Platform.Kernel.ImportExport.Import;

namespace Platform.Kernel.ImportExport.UnitTests.Import;

public sealed class ImportCellParserTests
{
    private static readonly ImportCellParser _parser = new(TestData.Texts, TestData.Shanghai);

    private static readonly ImportPlan _plan = ImportTestKit.MaterialPlan();

    /// <summary>按字段键给出单元格文本，其余列为空。</summary>
    private static ParsedRow Parse(params (string Key, string? Value)[] cells) =>
        _parser.Parse(_plan.Main.Columns, [.. _plan.Main.Columns.Select(column => cells.FirstOrDefault(cell => cell.Key == column.Field.Key).Value)]);

    private static readonly (string, string?)[] _required =
    [
        ("name", "法兰盘"),
        ("categoryId", "紧固件"),
        ("materialType", "外购件"),
        ("uomId", "个"),
    ];

    private static ParsedRow ParseWith(params (string Key, string? Value)[] extra) => Parse([.. _required.Where(cell => extra.All(item => item.Key != cell.Item1)), .. extra]);

    [Fact]
    public void Parse_ConvertsEachFieldType()
    {
        var parsed = ParseWith(
            ("ext.safety_stock", "12.5"),
            ("ext.shelf_life_days", "30"),
            ("ext.first_supply_date", "2026/3/5"),
            ("ext.last_inspected_at", "2026-03-05 14:30:00"),
            ("ext.surface_treatment", "阳极氧化"),
            ("ext.colors", "红、蓝"),
            ("ext.is_key_part", "是"));

        parsed.Errors.ShouldBeEmpty();
        parsed.Values["name"].GetString().ShouldBe("法兰盘");
        parsed.Values["materialType"].GetString().ShouldBe("purchased");

        var ext = parsed.Values["ext"];
        ext.GetProperty("safety_stock").GetString().ShouldBe("12.5");
        ext.GetProperty("shelf_life_days").GetInt64().ShouldBe(30);
        ext.GetProperty("first_supply_date").GetString().ShouldBe("2026-03-05");
        ext.GetProperty("last_inspected_at").GetString().ShouldBe("2026-03-05T14:30:00+08:00");
        ext.GetProperty("surface_treatment").GetString().ShouldBe("anodized");
        ext.GetProperty("colors").EnumerateArray().Select(item => item.GetString()).ShouldBe(["red", "blue"]);
        ext.GetProperty("is_key_part").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void Parse_ReferenceFields_KeepDisplayText()
    {
        var parsed = ParseWith();

        parsed.References["categoryId"].ShouldBe("紧固件");
        parsed.References["uomId"].ShouldBe("个");
        parsed.Values.ShouldNotContainKey("categoryId");
    }

    [Fact]
    public void Parse_AcceptsOptionValueAsWellAsLabel()
    {
        var parsed = ParseWith(("materialType", "self_made"));

        parsed.Errors.ShouldBeEmpty();
        parsed.Values["materialType"].GetString().ShouldBe("self_made");
    }

    [Fact]
    public void Parse_MissingRequired_Reports()
    {
        var parsed = Parse(("name", "只有名称"), ("spec", "M8"));

        parsed.Errors.Select(error => error.Field).ShouldBe(["categoryId", "materialType", "uomId"], ignoreOrder: true);
        parsed.Errors.ShouldAllBe(error => error.MessageKey == "validation.required");
    }

    [Theory]
    [InlineData("ext.shelf_life_days", "三十", "validation.integer")]
    [InlineData("ext.shelf_life_days", "1.5", "validation.integer")]
    [InlineData("ext.safety_stock", "1.2345", "validation.decimal_scale")]
    [InlineData("ext.safety_stock", "1,000", "validation.decimal")]
    [InlineData("ext.first_supply_date", "明天", "validation.date")]
    [InlineData("ext.last_inspected_at", "昨天", "validation.date")]
    [InlineData("ext.surface_treatment", "镀金", "validation.option_invalid")]
    [InlineData("ext.colors", "红、紫", "validation.option_invalid")]
    [InlineData("ext.is_key_part", "也许", "validation.option_invalid")]
    [InlineData("materialType", "不存在的类型", "validation.option_invalid")]
    public void Parse_InvalidCell_ReportsFieldError(string key, string text, string messageKey)
    {
        var parsed = ParseWith((key, text));

        parsed.Errors.ShouldContain(error => error.Field == key && error.MessageKey == messageKey);
    }

    [Fact]
    public void Parse_MultiReferenceFields_KeepDisplayText()
    {
        var field = new Platform.Kernel.Schemas.FormFieldSchema
        {
            Key = "departmentIds",
            Type = Platform.Kernel.Schemas.FieldType.MultiReference,
            Source = Platform.Kernel.Schemas.FieldSource.System,
            Label = "所属部门",
        };

        var parsed = _parser.Parse([new ImportColumn(field, "所属部门", false)], ["机加部、装配部"]);

        parsed.Errors.ShouldBeEmpty();
        parsed.References["departmentIds"].ShouldBe("机加部、装配部");
        parsed.Values.ShouldNotContainKey("departmentIds");
    }

    [Fact]
    public void Parse_IntegerWrittenAsWholeDecimal_IsAccepted()
    {
        ParseWith(("ext.shelf_life_days", "12.0")).Values["ext"].GetProperty("shelf_life_days").GetInt64().ShouldBe(12);
    }

    [Fact]
    public void Parse_DateTimeWithOffset_IsKeptInstant()
    {
        var parsed = ParseWith(("ext.last_inspected_at", "2026-03-05T06:30:00Z"));

        DateTimeOffset.Parse(parsed.Values["ext"].GetProperty("last_inspected_at").GetString()!, System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(new DateTimeOffset(2026, 3, 5, 6, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Parse_DecimalIsNotRoundedThroughDouble()
    {
        // 18 位有效数字超出双精度的 15 位：文本原样传给校验与处理器
        var lines = ImportTestKit.BomPlan().Details[0];
        var cells = lines.Columns.Select(column => column.Field.Key == "qty" ? "123456789012.123456" : column.Field.Key == "childMaterialId" ? "螺丝" : null).ToList();

        var parsed = _parser.Parse(lines.Columns, cells);

        parsed.Errors.ShouldBeEmpty();
        parsed.Values["qty"].GetString().ShouldBe("123456789012.123456");
    }

    [Fact]
    public void CellText_FormatsTypedCells()
    {
        ImportCellParser.CellText(null).ShouldBeNull();
        ImportCellParser.CellText("  ").ShouldBeNull();
        ImportCellParser.CellText(" 法兰盘 ").ShouldBe("法兰盘");
        ImportCellParser.CellText(12.5d).ShouldBe("12.5");
        ImportCellParser.CellText(1e30d).ShouldNotBeNull(); // 超出 decimal 范围也不抛异常
        ImportCellParser.CellText(double.NaN).ShouldNotBeNull();
        ImportCellParser.CellText(30d).ShouldBe("30");
        ImportCellParser.CellText(7).ShouldBe("7");
        ImportCellParser.CellText(new DateTime(2026, 3, 5)).ShouldBe("2026-03-05");
        ImportCellParser.CellText(new DateTime(2026, 3, 5, 14, 30, 0)).ShouldBe("2026-03-05 14:30:00");
        ImportCellParser.CellText(true).ShouldBe("TRUE");
    }

    [Fact]
    public void Parse_ValuesAreSaveRequestShaped()
    {
        var parsed = ParseWith(("ext.shelf_life_days", "5"));

        parsed.Values["ext"].ValueKind.ShouldBe(JsonValueKind.Object);
        parsed.Values.Keys.ShouldNotContain("ext.shelf_life_days");
    }
}
