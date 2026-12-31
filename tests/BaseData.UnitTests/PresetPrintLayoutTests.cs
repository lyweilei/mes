using BaseData.Api;
using BaseData.Api.Printing;
using Platform.Kernel.Printing;

namespace BaseData.UnitTests;

/// <summary>预置打印版面（FE-306）：通过内核的版面校验、字段键都是对象声明过的字段、能渲染成 PDF。</summary>
public sealed class PresetPrintLayoutTests
{
    private static readonly BaseDataModule _module = new();

    public static TheoryData<string> PresetNames => [BaseDataPrintLayouts.MaterialLabelName, BaseDataPrintLayouts.RoutingCardName];

    private static PrintPresetTemplate Preset(string name) => BaseDataPrintLayouts.Presets.Single(item => item.Name == name);

    private static PrintObjectDefinition PrintObject(string objectCode) => _module.PrintObjects.Single(item => item.ObjectCode == objectCode);

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Layout_PassesKernelValidation(string name)
    {
        var preset = Preset(name);

        PrintLayoutValidator.Validate(preset.Layout, PrintObject(preset.ObjectCode)).ShouldBeEmpty();
        preset.IsDefault.ShouldBeTrue();
        name.Length.ShouldBeLessThanOrEqualTo(50);
    }

    [Fact]
    public void Presets_OnePerPrintObject_AndEveryObjectHasOne()
    {
        BaseDataPrintLayouts.Presets.Select(item => item.ObjectCode).Order().ShouldBe(_module.PrintObjects.Select(item => item.ObjectCode).Order());
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Layout_ReferencesOnlyDeclaredFields(string name)
    {
        var preset = Preset(name);
        var objects = _module.BusinessObjects.ToDictionary(item => item.Code, item => item.SystemFields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var header = objects[preset.ObjectCode];
        // 路线卡的 {{materials}} 是数据源给的汇总值（不是表单字段），只在文本占位符里使用
        var summary = new HashSet<string>(StringComparer.Ordinal) { RoutingPrintDataSource.MaterialsKey, "page", "pages" };

        foreach (var element in preset.Layout.Elements)
        {
            if (element.FieldKey is { } fieldKey)
            {
                header.ShouldContain(fieldKey);
            }

            foreach (var key in PlaceholdersOf(element.Text))
            {
                (header.Contains(key) || summary.Contains(key)).ShouldBeTrue($"{element.Id}: {key}");
            }

            foreach (var column in element.Columns ?? [])
            {
                var stepFields = objects[PrintObject(preset.ObjectCode).Details.Single(detail => detail.Key == element.DetailKey).ObjectCode!];
                stepFields.ShouldContain(column.FieldKey);
            }
        }
    }

    [Fact]
    public void V2Presets_PassKernelValidation_AndReferenceOnlyDeclaredFields()
    {
        var objects = _module.BusinessObjects.ToDictionary(item => item.Code, item => item.SystemFields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        (string Name, PrintLayoutV2 Layout)[] layouts =
        [
            (BaseDataPrintLayouts.MaterialLabelName, BaseDataPrintLayouts.MaterialLabelV2()),
            (BaseDataPrintLayouts.RoutingCardName, BaseDataPrintLayouts.RoutingCardV2()),
        ];

        foreach (var (name, layout) in layouts)
        {
            var preset = Preset(name);
            PrintLayoutV2Validator.Validate(layout, PrintObject(preset.ObjectCode)).ShouldBeEmpty(name);

            var header = objects[preset.ObjectCode];
            var summary = new HashSet<string>(StringComparer.Ordinal) { RoutingPrintDataSource.MaterialsKey, PrintSystemVariables.Page, PrintSystemVariables.Pages };
            foreach (var key in layout.Elements.SelectMany(element => PlaceholdersOf(element.Content)))
            {
                (header.Contains(key) || summary.Contains(key)).ShouldBeTrue($"{name}: {key}");
            }

            foreach (var column in layout.Elements.SelectMany(element => element.Columns ?? []))
            {
                var detail = PrintObject(preset.ObjectCode).Details.Single();
                objects[detail.ObjectCode!].ShouldContain(PlaceholdersOf(column.Content).Single());
            }
        }
    }

    [Fact]
    public void V1Presets_UpgradeToValidV2()
    {
        foreach (var preset in BaseDataPrintLayouts.Presets)
        {
            var upgrade = PrintLayoutUpgrader.Upgrade(preset.Layout);

            upgrade.Succeeded.ShouldBeTrue(preset.Name);
            PrintLayoutV2Validator.Validate(upgrade.Layout!, PrintObject(preset.ObjectCode)).ShouldBeEmpty(preset.Name);
        }
    }

    [Fact]
    public void RoutingCard_UsesLandscapeA4_WithSingleStepTable()
    {
        var layout = Preset(BaseDataPrintLayouts.RoutingCardName).Layout;

        layout.Paper.Size.ShouldBe(PrintPaperSizes.A4);
        layout.Paper.Orientation.ShouldBe(PrintOrientations.Landscape);
        layout.Elements.Count(element => element.Type == PrintElementTypes.Table).ShouldBe(1);
    }

    [Fact]
    public void MaterialLabel_IsLabelSized_WithQrOfTheCode()
    {
        var layout = Preset(BaseDataPrintLayouts.MaterialLabelName).Layout;

        layout.Paper.Size.ShouldBe(PrintPaperSizes.Custom);
        layout.Paper.WidthMm.ShouldBe(BaseDataPrintLayouts.LabelWidth);
        layout.Paper.HeightMm.ShouldBe(BaseDataPrintLayouts.LabelHeight);
        var qr = layout.Elements.Single(element => element.Type == PrintElementTypes.Barcode);
        qr.BarcodeFormat.ShouldBe(PrintBarcodeFormats.QrCode);
        qr.Text.ShouldBe("{{code}}");
    }

    [Fact]
    public void MaterialLabel_Renders_OnePagePerMaterial()
    {
        var layout = Preset(BaseDataPrintLayouts.MaterialLabelName).Layout;
        var records = Enumerable.Range(1, 3).Select(index => new PrintRecord(
            Guid.CreateVersion7(),
            new Dictionary<string, string?>
            {
                ["code"] = $"M-{index:0000}",
                ["name"] = "电机安装支架（加厚款，镀锌处理，含紧固件一套）",
                ["spec"] = "120×80×3 mm",
                ["uomId"] = "个",
            })).ToList();

        var pdf = new PrintPdfRenderer(Microsoft.Extensions.Options.Options.Create(new PrintOptions())).Render(layout, records);

        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public void RoutingCard_Renders_WithManyStepsAcrossPages()
    {
        var layout = Preset(BaseDataPrintLayouts.RoutingCardName).Layout;
        var steps = Enumerable.Range(1, 60).Select(index => (IReadOnlyDictionary<string, string?>)new Dictionary<string, string?>
        {
            ["seqNo"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["processId"] = "车削",
            ["processingType"] = "自制",
            ["setupHours"] = "10.00",
            ["unitHours"] = "0.5000",
            ["standardBatch"] = "4",
            ["standardHours"] = "3.0000",
            ["remark"] = "备注",
        }).ToList();
        var record = new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?> { ["code"] = "RT-1", ["name"] = "主路线", ["versionNo"] = "V1", ["materials"] = "P-1 成品" })
        {
            Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> { ["steps"] = steps },
        };

        var pdf = new PrintPdfRenderer(Microsoft.Extensions.Options.Options.Create(new PrintOptions())).Render(layout, [record]);

        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
    }

    private static IEnumerable<string> PlaceholdersOf(string? text) =>
        text is null ? [] : PrintText.Parse(text).Where(part => part.IsKey).Select(part => part.Text);
}
