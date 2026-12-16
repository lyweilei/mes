namespace Platform.Kernel.Printing.UnitTests;

public sealed class PrintLayoutValidatorTests
{
    private static readonly PrintObjectDefinition _object = new("x.doc") { Details = [new PrintDetailDefinition("lines")] };

    private static PrintLayout Layout(PrintPaper? paper = null, params PrintElement[] elements) => new()
    {
        Paper = paper ?? new PrintPaper { Size = PrintPaperSizes.A4 },
        Elements = elements,
    };

    private static PrintElement Text(string id = "e1", double x = 0, double y = 0, double width = 50, string? text = "{{code}}", string band = PrintBands.Body) =>
        new() { Id = id, Type = PrintElementTypes.Text, Band = band, X = x, Y = y, Width = width, Text = text };

    private static IReadOnlyList<string> Fields(PrintLayout layout) => [.. PrintLayoutValidator.Validate(layout, _object).Select(error => error.Field)];

    [Fact]
    public void Valid_Layout_HasNoErrors() => Fields(Layout(null, Text())).ShouldBeEmpty();

    [Fact]
    public void Paper_CustomNeedsSize() =>
        Fields(Layout(new PrintPaper { Size = PrintPaperSizes.Custom })).ShouldBe(["paper.widthMm", "paper.heightMm"]);

    [Fact]
    public void Paper_UnknownSize_Rejected() =>
        Fields(Layout(new PrintPaper { Size = "B5" })).ShouldBe(["paper.size"]);

    [Fact]
    public void Paper_MarginsLeavingNoRoom_Rejected() =>
        Fields(Layout(new PrintPaper { Size = PrintPaperSizes.Custom, WidthMm = 30, HeightMm = 30, MarginMm = 20 })).ShouldBe(["paper.marginMm"]);

    [Fact]
    public void Landscape_SwapsWidthAndHeight()
    {
        var area = PrintLayoutValidator.Area(new PrintPaper { Size = PrintPaperSizes.A4, Orientation = PrintOrientations.Landscape, MarginMm = 0 });

        area.PageWidth.ShouldBe(297);
        area.PageHeight.ShouldBe(210);
    }

    [Fact]
    public void Element_OutsideContentWidth_Rejected() =>
        Fields(Layout(null, Text(x: 150, width: 50))).ShouldBe(["elements[0].width"]);

    [Fact]
    public void Element_DuplicateId_Rejected() =>
        Fields(Layout(null, Text("a"), Text("a"))).ShouldBe(["elements[1].id"]);

    [Fact]
    public void Element_HeaderBandWithoutHeaderHeight_Rejected() =>
        Fields(Layout(null, Text(band: PrintBands.Header))).ShouldBe(["elements[0].band"]);

    [Fact]
    public void Element_InFooterBeyondBand_Rejected() =>
        Fields(Layout(new PrintPaper { Size = PrintPaperSizes.A4, FooterHeightMm = 10 }, Text(y: 12, band: PrintBands.Footer))).ShouldBe(["elements[0].y"]);

    [Fact]
    public void Text_Empty_Rejected() =>
        Fields(Layout(null, Text(text: ""))).ShouldBe(["elements[0].text"]);

    [Fact]
    public void Barcode_RequiresFormatContentAndHeight() =>
        Fields(Layout(null, new PrintElement { Id = "b", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 0, Width = 20 }))
            .ShouldBe(["elements[0].height"]);

    [Fact]
    public void Barcode_UnknownFormat_Rejected() =>
        Fields(Layout(null, new PrintElement { Id = "b", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 0, Width = 20, Height = 20, BarcodeFormat = "ean13", Text = "1" }))
            .ShouldBe(["elements[0].barcodeFormat"]);

    [Fact]
    public void Table_UnknownDetail_Rejected() =>
        Fields(Layout(null, Table(detailKey: "nope"))).ShouldBe(["elements[0].detailKey"]);

    [Fact]
    public void Table_OnlyInBody() =>
        Fields(Layout(new PrintPaper { Size = PrintPaperSizes.A4, HeaderHeightMm = 40 }, Table(band: PrintBands.Header))).ShouldBe(["elements[0].band"]);

    [Fact]
    public void Table_FixedColumnsWiderThanTable_Rejected() =>
        Fields(Layout(null, Table(width: 40, columns: [new PrintTableColumn { Title = "a", FieldKey = "a", Width = 30 }, new PrintTableColumn { Title = "b", FieldKey = "b", Width = 30 }])))
            .ShouldBe(["elements[0].columns"]);

    [Fact]
    public void Table_MoreThanOne_Rejected() =>
        Fields(Layout(null, Table("t1"), Table("t2"))).ShouldBe(["elements"]);

    [Fact]
    public void Image_MustBeSmallPngOrJpeg()
    {
        Image("data:image/gif;base64,AAAA").ShouldBe(["elements[0].imageData"]);
        Image("data:image/png;base64,!!!").ShouldBe(["elements[0].imageData"]);
        Image("data:image/png;base64," + Convert.ToBase64String(new byte[PrintLayoutValidator.MaxImageBytes + 1])).ShouldBe(["elements[0].imageData"]);
        Image("data:image/png;base64," + Convert.ToBase64String(new byte[100])).ShouldBe(["elements[0].imageData"]);
        Image("data:image/png;base64," + Pixel).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(6, true, false)]
    [InlineData(12, true, true)]
    public void Code128_CaptionNeedsRoom(double height, bool showText, bool valid) =>
        Fields(Layout(null, new PrintElement { Id = "b", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 0, Width = 40, Height = height, BarcodeFormat = PrintBarcodeFormats.Code128, Text = "{{code}}", ShowText = showText }))
            .ShouldBe(valid ? [] : ["elements[0].height"]);

    [Fact]
    public void Image_SignatureOnlyButUndecodable_Rejected() =>
        Image("data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0])).ShouldBe(["elements[0].imageData"]);

    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public void Table_AutoColumnsNeedRoom_Rejected() =>
        Fields(Layout(null, Table(width: 40, columns: [new PrintTableColumn { Title = "a", FieldKey = "a", Width = 40 }, new PrintTableColumn { Title = "b", FieldKey = "b" }])))
            .ShouldBe(["elements[0].columns"]);

    [Fact]
    public void Body_FixedElementBelowBody_Rejected() =>
        Fields(Layout(null, Text(y: 5000))).ShouldBe(["elements[0].y"]);

    [Fact]
    public void Body_TableStartBelowBody_Rejected() =>
        Fields(Layout(null, Table() with { Y = 300 })).ShouldBe(["elements[0].y"]);

    [Fact]
    public void FieldKey_MustLookLikeAKey() =>
        Fields(Layout(null, new PrintElement { Id = "f", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 0, Y = 0, Width = 20, FieldKey = "a b" }))
            .ShouldBe(["elements[0].fieldKey"]);

    private static PrintElement Table(string id = "t", double width = 100, string detailKey = "lines", string band = PrintBands.Body, IReadOnlyList<PrintTableColumn>? columns = null) =>
        new() { Id = id, Type = PrintElementTypes.Table, Band = band, X = 0, Y = 0, Width = width, DetailKey = detailKey, Columns = columns ?? [new PrintTableColumn { Title = "名称", FieldKey = "name" }] };

    private static IReadOnlyList<string> Image(string data) =>
        Fields(Layout(null, new PrintElement { Id = "i", Type = PrintElementTypes.Image, Band = PrintBands.Body, X = 0, Y = 0, Width = 20, Height = 20, ImageData = data }));
}
