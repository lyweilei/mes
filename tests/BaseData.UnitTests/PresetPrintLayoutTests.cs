using BaseData.Api;
using BaseData.Api.Printing;
using Microsoft.Extensions.Options;
using Platform.Kernel.Printing;

namespace BaseData.UnitTests;

/// <summary>预置打印版面（FE-306，v2）：通过内核的版面校验、字段键都是对象声明过的字段、能渲染成 PDF；旧版 v1 版面仍能升级。</summary>
public sealed class PresetPrintLayoutTests
{
    private static readonly BaseDataModule _module = new();

    public static TheoryData<string> PresetNames => [BaseDataPrintLayouts.MaterialLabelName, BaseDataPrintLayouts.RoutingCardName];

    private static PrintPresetTemplate Preset(string name) => BaseDataPrintLayouts.Presets.Single(item => item.Name == name);

    private static PrintObjectDefinition PrintObject(string objectCode) => _module.PrintObjects.Single(item => item.ObjectCode == objectCode);

    private static PrintPdfRendererV2 Renderer() => new(Options.Create(new PrintOptions()));

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Layout_PassesKernelValidation(string name)
    {
        var preset = Preset(name);

        PrintLayoutV2Validator.Validate(preset.Layout, PrintObject(preset.ObjectCode)).ShouldBeEmpty();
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
        var objects = _module.BusinessObjects.ToDictionary(item => item.Code, item => item.SystemFields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var preset = Preset(name);
        var header = objects[preset.ObjectCode];
        // 路线卡的 {{materials}} 是数据源给的汇总值（不是表单字段），页码是系统变量
        var summary = new HashSet<string>(StringComparer.Ordinal) { RoutingPrintDataSource.MaterialsKey, PrintSystemVariables.Page, PrintSystemVariables.Pages };

        foreach (var key in preset.Layout.Elements.SelectMany(element => PlaceholdersOf(element.Content)))
        {
            (header.Contains(key) || summary.Contains(key)).ShouldBeTrue($"{name}: {key}");
        }

        foreach (var column in preset.Layout.Elements.SelectMany(element => element.Columns ?? []))
        {
            var detail = PrintObject(preset.ObjectCode).Details.Single();
            objects[detail.ObjectCode!].ShouldContain(PlaceholdersOf(column.Content).Single());
        }
    }

    [Fact]
    public void V1Layouts_StillUpgradeToValidV2()
    {
        (PrintLayout Layout, string ObjectCode)[] legacy =
        [
            (BaseDataPrintLayouts.MaterialLabel(), Preset(BaseDataPrintLayouts.MaterialLabelName).ObjectCode),
            (BaseDataPrintLayouts.RoutingCard(), Preset(BaseDataPrintLayouts.RoutingCardName).ObjectCode),
        ];

        foreach (var (layout, objectCode) in legacy)
        {
            var upgrade = PrintLayoutUpgrader.Upgrade(layout);

            upgrade.Succeeded.ShouldBeTrue(objectCode);
            PrintLayoutV2Validator.Validate(upgrade.Layout!, PrintObject(objectCode)).ShouldBeEmpty(objectCode);
        }
    }

    [Fact]
    public void RoutingCard_UsesLandscapeA4_WithSingleStepTable()
    {
        var layout = Preset(BaseDataPrintLayouts.RoutingCardName).Layout;

        layout.Paper.Size.ShouldBe(PrintPaperPresets.A4);
        layout.Paper.Orientation.ShouldBe(PrintOrientations.Landscape);
        layout.Elements.Count(element => element.Type == PrintElementTypesV2.DynamicTable).ShouldBe(1);
    }

    [Fact]
    public void MaterialLabel_IsLabelSized_WithQrOfTheCode()
    {
        var layout = Preset(BaseDataPrintLayouts.MaterialLabelName).Layout;

        layout.Paper.WidthMm.ShouldBe(BaseDataPrintLayouts.LabelWidth);
        layout.Paper.HeightMm.ShouldBe(BaseDataPrintLayouts.LabelHeight);
        layout.Elements.Single(element => element.Type == PrintElementTypesV2.QrCode).Content.ShouldBe("{{code}}");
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

        Renderer().RenderImages(layout, records).Count.ShouldBe(3);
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

        Renderer().RenderImages(layout, [record]).Count.ShouldBeGreaterThan(1);
    }

    private static IEnumerable<string> PlaceholdersOf(string? text) =>
        text is null ? [] : PrintText.Parse(text).Where(part => part.IsKey).Select(part => part.Text);
}
