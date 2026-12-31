using System.Text.Json;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>v1 → v2 版面升级（BE-322）：坐标换算、元素对应、无法转换时给出原因，升级结果能通过 v2 校验。</summary>
public sealed class PrintLayoutUpgraderTests
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static readonly PrintObjectDefinition _object = new("x.doc") { Details = [new PrintDetailDefinition("lines")] };

    private static PrintLayout V1(PrintPaper paper, params PrintElement[] elements) => new() { Paper = paper, Elements = elements };

    [Fact]
    public void Paper_LandscapeA4_BecomesSwappedPresetWithUniformMargin()
    {
        var result = PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A4, Orientation = PrintOrientations.Landscape, MarginMm = 8 }));

        result.Succeeded.ShouldBeTrue();
        var paper = result.Layout!.Paper;
        (paper.Size, paper.WidthMm, paper.HeightMm).ShouldBe((PrintPaperPresets.A4, 297d, 210d));
        paper.Margin.ShouldBe(new PrintMargin(8, 8, 8, 8));
        paper.Orientation.ShouldBe(PrintOrientations.Landscape);
    }

    [Fact]
    public void Paper_A5_BecomesCustomWithItsSize()
    {
        var paper = PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A5 })).Layout!.Paper;

        (paper.Size, paper.WidthMm, paper.HeightMm).ShouldBe((PrintPaperPresets.Custom, 148d, 210d));
    }

    [Fact]
    public void Bands_BecomeReservedHeightAndElementsAreOffsetToPaperCoordinates()
    {
        var v1 = V1(
            new PrintPaper { Size = PrintPaperSizes.A4, MarginMm = 10, HeaderHeightMm = 20, FooterHeightMm = 8 },
            Element("h", PrintBands.Header, 5, 2),
            Element("b", PrintBands.Body, 5, 2),
            Element("f", PrintBands.Footer, 5, 2));

        var layout = PrintLayoutUpgrader.Upgrade(v1).Layout!;

        layout.Header!.HeightMm.ShouldBe(20);
        layout.Footer!.HeightMm.ShouldBe(8);
        var byId = layout.Elements.ToDictionary(item => item.Id);
        (byId["h"].X, byId["h"].Y, byId["h"].RepeatEveryPage).ShouldBe((15d, 12d, true));
        (byId["b"].X, byId["b"].Y, byId["b"].RepeatEveryPage).ShouldBe((15d, 32d, null));
        (byId["f"].X, byId["f"].Y, byId["f"].RepeatEveryPage).ShouldBe((15d, 281d, true));
    }

    [Fact]
    public void FieldElement_BecomesTextWithLabelAndPlaceholder_AndPagePlaceholdersGetSysPrefix()
    {
        var v1 = V1(
            new PrintPaper { Size = PrintPaperSizes.A4 },
            new PrintElement { Id = "f", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 0, Y = 0, Width = 50, FieldKey = "code", Label = "编码：" },
            new PrintElement { Id = "t", Type = PrintElementTypes.Text, Band = PrintBands.Body, X = 0, Y = 10, Width = 50, Text = "第 {{page}} / {{pages}} 页" });

        var elements = PrintLayoutUpgrader.Upgrade(v1).Layout!.Elements;

        elements[0].Content.ShouldBe("编码：{{code}}");
        elements[1].Content.ShouldBe("第 {{sys.page}} / {{sys.pages}} 页");
        elements.ShouldAllBe(item => item.Type == PrintElementTypesV2.Text && item.FontSize == 10);
    }

    [Fact]
    public void Table_BecomesDynamicTableWithColumns()
    {
        var v1 = V1(
            new PrintPaper { Size = PrintPaperSizes.A4 },
            new PrintElement
            {
                Id = "t",
                Type = PrintElementTypes.Table,
                Band = PrintBands.Body,
                X = 0,
                Y = 0,
                Width = 190,
                DetailKey = "lines",
                RowHeight = 8,
                FontSize = 9,
                Columns = [new PrintTableColumn { Title = "数量", FieldKey = "qty", Width = 30, Align = PrintAligns.Right }, new PrintTableColumn { Title = "备注", FieldKey = "remark" }],
            });

        var table = PrintLayoutUpgrader.Upgrade(v1).Layout!.Elements.Single();

        table.Type.ShouldBe(PrintElementTypesV2.DynamicTable);
        table.DataSource.ShouldBe("lines");
        table.RowHeight.ShouldBe(8);
        table.Columns![0].Content.ShouldBe("{{qty}}");
        table.Columns[0].Width.ShouldBe(30);
        table.Columns[0].RowStyle!.Align.ShouldBe(PrintAligns.Right);
        table.Columns[1].Width.ShouldBeNull();
    }

    [Fact]
    public void Lines_BecomeLineOrRect()
    {
        PrintElement Line(string shape) => new() { Id = shape, Type = PrintElementTypes.Line, Band = PrintBands.Body, X = 0, Y = 0, Width = 40, Height = 20, Shape = shape };
        var elements = PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A4 }, Line("horizontal"), Line("vertical"), Line("rect"))).Layout!.Elements;

        (elements[0].Type, elements[0].X2, elements[0].Y2).ShouldBe((PrintElementTypesV2.Line, 50d, 10d));
        (elements[1].Type, elements[1].X2, elements[1].Y2).ShouldBe((PrintElementTypesV2.Line, 10d, 30d));
        (elements[2].Type, elements[2].Width, elements[2].Height).ShouldBe((PrintElementTypesV2.Rect, 40d, 20d));
    }

    [Fact]
    public void QrCode_Converts_ButCode128AndImagesCannot()
    {
        PrintElement Barcode(string format) => new() { Id = "b", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 0, Width = 20, Height = 20, Text = "{{code}}", BarcodeFormat = format };

        PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A4 }, Barcode(PrintBarcodeFormats.QrCode))).Layout!.Elements.Single().Type.ShouldBe(PrintElementTypesV2.QrCode);

        var code128 = PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A4 }, Barcode(PrintBarcodeFormats.Code128)));
        code128.Succeeded.ShouldBeFalse();
        code128.Reason.ShouldBe("elements[0]");

        var image = new PrintElement { Id = "i", Type = PrintElementTypes.Image, Band = PrintBands.Body, X = 0, Y = 0, Width = 20, Height = 20, ImageData = "data:image/png;base64,AAAA" };
        PrintLayoutUpgrader.Upgrade(V1(new PrintPaper { Size = PrintPaperSizes.A4 }, image)).Succeeded.ShouldBeFalse();
    }

    [Fact]
    public void UpgradedLayout_PassesV2ValidationAndRoundTripsThroughJson()
    {
        var v1 = V1(
            new PrintPaper { Size = PrintPaperSizes.A4, Orientation = PrintOrientations.Landscape, MarginMm = 10, HeaderHeightMm = 22, FooterHeightMm = 8 },
            new PrintElement { Id = "title", Type = PrintElementTypes.Text, Band = PrintBands.Header, X = 0, Y = 0, Width = 200, Height = 9, Text = "标题", FontSize = 16 },
            new PrintElement
            {
                Id = "lines",
                Type = PrintElementTypes.Table,
                Band = PrintBands.Body,
                X = 0,
                Y = 2,
                Width = 277,
                Height = 20,
                DetailKey = "lines",
                Columns = [new PrintTableColumn { Title = "名称", FieldKey = "name" }],
            },
            new PrintElement { Id = "page", Type = PrintElementTypes.Text, Band = PrintBands.Footer, X = 0, Y = 1, Width = 277, Height = 5, Text = "{{page}}" });

        var layout = PrintLayoutUpgrader.Upgrade(v1).Layout!;

        PrintLayoutV2Validator.Validate(layout, _object).ShouldBeEmpty();
        var json = JsonSerializer.Serialize(layout, _json);
        JsonSerializer.Deserialize<PrintLayoutV2>(json, _json)!.Elements.Count.ShouldBe(3);
    }

    private static PrintElement Element(string id, string band, double x, double y) =>
        new() { Id = id, Type = PrintElementTypes.Text, Band = band, X = x, Y = y, Width = 40, Height = 5, Text = "x" };
}
