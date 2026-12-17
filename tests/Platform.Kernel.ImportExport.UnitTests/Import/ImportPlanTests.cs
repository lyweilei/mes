using Platform.Kernel.ImportExport.Import;
using Platform.Kernel.Importing;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.ImportExport.UnitTests.Import;

public sealed class ImportPlanTests
{
    [Fact]
    public void Material_ColumnsExcludeReadonlyAttachmentAndFormulaFields()
    {
        var plan = ImportTestKit.MaterialPlan();

        var keys = plan.Main.Columns.Select(column => column.Field.Key).ToList();
        keys.ShouldContain("name");
        keys.ShouldContain("ext.safety_stock");
        keys.ShouldNotContain("code"); // 只读（编码由编码规则生成）
        keys.ShouldNotContain("status"); // 只读（状态由流转维护）
        keys.ShouldNotContain("images"); // 附件
        keys.ShouldNotContain("ext.drawings");
        keys.ShouldNotContain("ext.unit_weight_kg"); // 计算字段
        plan.Details.ShouldBeEmpty();
        plan.Main.Name.ShouldBe(TestData.MaterialTitle);
    }

    [Fact]
    public void Material_RequiredColumnsFollowTheForm()
    {
        var plan = ImportTestKit.MaterialPlan();

        plan.Main.Columns.Where(column => column.Required).Select(column => column.Field.Key)
            .ShouldBe(["name", "categoryId", "materialType", "uomId"], ignoreOrder: true);
    }

    [Fact]
    public void ExcludedFields_HaveNoColumn()
    {
        var plan = ImportPlanner.Build(
            new ImportObjectDefinition("basedata.material") { ExcludedFields = ["spec", "ext.legacy_code"] },
            TestData.Read<FormSchema>("material.form.json"),
            TestData.MaterialTitle,
            TestData.Texts);

        plan.Main.Columns.Select(column => column.Field.Key).ShouldNotContain("spec");
        plan.Main.Columns.Select(column => column.Field.Key).ShouldNotContain("ext.legacy_code");
    }

    [Fact]
    public void Bom_HasDetailSheetLinkedByKeyField()
    {
        var plan = ImportTestKit.BomPlan();

        plan.Details.Count.ShouldBe(1);
        var lines = plan.Details[0];
        lines.Key.ShouldBe("lines");
        lines.LinkHeader.ShouldBe(ImportTestKit.Header(plan.Main, "code"));
        lines.Columns.Select(column => column.Field.Key).ShouldNotContain("lineNo"); // 只读
        lines.Columns.Select(column => column.Field.Key).ShouldContain("ext.position_no");
        plan.Main.Columns.First(column => column.Field.Key == "code").Required.ShouldBeTrue(); // 关联键必填，即使表单里只读
        plan.Sheets.Select(sheet => sheet.Name).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void DuplicateLabels_GetFieldKeySuffix()
    {
        var schema = TestData.Read<FormSchema>("material.form.json");
        var renamed = schema.Fields.Select(field => field.Key == "spec" ? field with { Label = "物料名称", LabelKey = null } : field).ToList();
        var plan = ImportPlanner.Build(new ImportObjectDefinition("basedata.material"), schema with { Fields = renamed }, TestData.MaterialTitle, TestData.Texts);

        plan.Main.Columns.First(column => column.Field.Key == "spec").Header.ShouldBe("物料名称(spec)");
        plan.Main.Columns.First(column => column.Field.Key == "name").Header.ShouldBe("物料名称(name)");
    }

    [Theory]
    [InlineData("名称", "名称")]
    [InlineData("名称*", "名称")]
    [InlineData(" 名称 ＊", "名称")]
    [InlineData(null, "")]
    public void NormalizeHeader_StripsRequiredMark(string? header, string expected) =>
        ImportPlanner.NormalizeHeader(header).ShouldBe(expected);

    [Fact]
    public async Task Template_HasSheetsHeadersAndInstructions()
    {
        var plan = ImportTestKit.BomPlan();

        var bytes = await ImportTemplateBuilder.BuildAsync(plan, new ImportMessages(TestData.Texts), TestData.Texts, CancellationToken.None);

        var names = ImportWorkbook.SheetNames(bytes);
        names.ShouldBe([plan.Main.Name, plan.Details[0].Name, TestData.Texts.Text("ui.kernel.import.template.instructions")]);

        var main = ImportWorkbook.ReadSheet(bytes, plan.Main.Name);
        main.Count.ShouldBe(1);
        main[0].Cells.Select(ImportCellParser.CellText).ShouldBe(plan.Main.Columns.Select(ImportPlanner.DisplayHeader));

        var lines = ImportWorkbook.ReadSheet(bytes, plan.Details[0].Name);
        ImportCellParser.CellText(lines[0].Cells[0]).ShouldBe(plan.Details[0].LinkHeader + "*");

        var instructions = ImportWorkbook.ReadSheet(bytes, names[2]);
        instructions.Count.ShouldBe(1 + plan.Main.Columns.Count + 1 + plan.Details[0].Columns.Count);
        instructions.Select(row => ImportCellParser.CellText(row.Cells.ElementAtOrDefault(3))).ShouldContain(text => text != null && text.Contains("yyyy-MM-dd", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Template_ListsSelectableOptions()
    {
        var plan = ImportTestKit.MaterialPlan();

        var bytes = await ImportTemplateBuilder.BuildAsync(plan, new ImportMessages(TestData.Texts), TestData.Texts, CancellationToken.None);

        var rows = ImportWorkbook.ReadSheet(bytes, TestData.Texts.Text("ui.kernel.import.template.instructions"));
        var line = rows.Select(row => row.Cells.Select(ImportCellParser.CellText).ToArray()).First(cells => cells.ElementAtOrDefault(1) == ImportTestKit.Header(plan.Main, "materialType"));
        line[2].ShouldBe(TestData.Texts.Text("common.value.yes"));
        line[3]!.ShouldContain("外购件");
    }
}
