namespace Platform.Kernel.Printing.UnitTests;

/// <summary>打印版面 v2 的校验（BE-322）。</summary>
public sealed class PrintLayoutV2ValidatorTests
{
    private static readonly PrintObjectDefinition _object = new("x.doc") { Details = [new PrintDetailDefinition("lines")] };

    private static PrintLayoutV2 Layout(PrintPaperV2? paper = null, PrintHeaderFooter? header = null, PrintHeaderFooter? footer = null, string? mode = null, params PrintElementV2[] elements) => new()
    {
        Paper = paper ?? A4(),
        Header = header,
        Footer = footer,
        Mode = mode,
        Elements = elements,
    };

    private static PrintPaperV2 A4() => new() { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 };

    private static PrintElementV2 Text(string id = "t1", string? content = "{{code}}") =>
        new() { Id = id, Type = PrintElementTypesV2.Text, X = 10, Y = 10, Width = 50, Height = 6, Content = content };

    private static PrintElementV2 Table(string id = "d1", string source = "lines") => new()
    {
        Id = id,
        Type = PrintElementTypesV2.DynamicTable,
        X = 10,
        Y = 40,
        Width = 190,
        Height = 20,
        DataSource = source,
        Columns = [new PrintColumn { Title = "数量", Content = "{{qty}}", Format = PrintFormats.Number, Decimals = 2, Total = true }],
    };

    private static IReadOnlyList<string> Fields(PrintLayoutV2 layout) => [.. PrintLayoutV2Validator.Validate(layout, _object).Select(error => error.Field)];

    [Fact]
    public void Valid_Layout_HasNoErrors() => Fields(Layout(elements: [Text(), Table()])).ShouldBeEmpty();

    [Fact]
    public void Version_MustBe2() =>
        Fields(Layout(elements: Text()) with { Version = 1 }).ShouldBe(["version"]);

    [Fact]
    public void Paper_PresetMustMatchStandardSizeInEitherOrientation()
    {
        Fields(Layout(new PrintPaperV2 { Size = PrintPaperPresets.A4, WidthMm = 297, HeightMm = 210, Orientation = PrintOrientations.Landscape })).ShouldBeEmpty();
        Fields(Layout(new PrintPaperV2 { Size = PrintPaperPresets.A4, WidthMm = 200, HeightMm = 297 })).ShouldBe(["paper.size"]);
        Fields(Layout(new PrintPaperV2 { Size = "B5", WidthMm = 100, HeightMm = 100 })).ShouldBe(["paper.size"]);
    }

    [Fact]
    public void Paper_CustomRangeAndMarginsChecked()
    {
        Fields(Layout(new PrintPaperV2 { Size = PrintPaperPresets.Custom, WidthMm = 10, HeightMm = 100 })).ShouldBe(["paper.widthMm"]);
        Fields(Layout(new PrintPaperV2 { Size = PrintPaperPresets.Custom, WidthMm = 30, HeightMm = 30, Margin = new PrintMargin(20, 20, 20, 20) })).ShouldBe(["paper.margin"]);
        Fields(Layout(new PrintPaperV2 { Size = PrintPaperPresets.Custom, WidthMm = 100, HeightMm = 100, Background = "red" })).ShouldBe(["paper.background"]);
    }

    [Fact]
    public void HeaderFooter_RangesAndReservedSpace()
    {
        Fields(Layout(header: new PrintHeaderFooter { BorderWidth = 4 })).ShouldBe(["header.borderWidth"]);
        Fields(Layout(footer: new PrintHeaderFooter { HeightMm = 2 })).ShouldBe(["footer.heightMm"]);
        Fields(Layout(
            new PrintPaperV2 { Size = PrintPaperPresets.Custom, WidthMm = 100, HeightMm = 60 },
            header: new PrintHeaderFooter { HeightMm = 20 },
            footer: new PrintHeaderFooter { HeightMm = 20 })).ShouldBe(["paper.margin"]);
    }

    [Fact]
    public void Elements_DuplicateIdAndUnknownType()
    {
        Fields(Layout(elements: [Text("a"), Text("a")])).ShouldBe(["elements[1].id"]);
        Fields(Layout(elements: new PrintElementV2 { Id = "z", Type = "barcode", Width = 1, Height = 1 })).ShouldBe(["elements[0].type"]);
    }

    [Fact]
    public void Elements_MustStayOnPaper()
    {
        Fields(Layout(elements: Text() with { X = 190, Width = 50 })).ShouldBe(["elements[0].width"]);
        Fields(Layout(elements: Text() with { Y = 295, Height = 10 })).ShouldBe(["elements[0].height"]);
    }

    [Fact]
    public void DynamicTable_AtMostOne_AndSourceMustBeDeclared()
    {
        Fields(Layout(elements: [Table("a"), Table("b")])).ShouldBe(["elements"]);
        Fields(Layout(elements: Table(source: "nope"))).ShouldBe(["elements[0].dataSource"]);
        Fields(Layout(elements: Table(source: PrintDataSources.Main))).ShouldBeEmpty();
    }

    [Fact]
    public void DynamicTable_ColumnRules()
    {
        var bad = Table() with
        {
            Columns =
            [
                new PrintColumn { Title = "a", Content = "x", Format = PrintFormats.Default, Decimals = 2, Subtotal = true },
                new PrintColumn { Title = "b", Content = "y", Format = PrintFormats.Number, Thousands = true, Uppercase = true },
            ],
        };

        Fields(Layout(elements: bad)).ShouldBe(["elements[0].columns[0].decimals", "elements[0].columns[0].format", "elements[0].columns[1].uppercase"]);
    }

    [Fact]
    public void DynamicTable_FixedColumnWidthsCannotExceedElementWidth()
    {
        var wide = Table() with
        {
            Columns = [new PrintColumn { Title = "a", Content = "x", Width = 120 }, new PrintColumn { Title = "b", Content = "y", Width = 120 }],
        };

        Fields(Layout(elements: wide)).ShouldBe(["elements[0].columns"]);
    }

    [Fact]
    public void Text_FormatOptionsMustBeConsistent()
    {
        Fields(Layout(elements: Text() with { Format = PrintFormats.Date, DateForm = "yyyy-MM-dd" })).ShouldBeEmpty();
        Fields(Layout(elements: Text() with { DateForm = "yyyy-MM-dd" })).ShouldBe(["elements[0].dateForm"]);
        Fields(Layout(elements: Text() with { Format = PrintFormats.Number, Thousands = true, Uppercase = true })).ShouldBe(["elements[0].uppercase"]);
        Fields(Layout(elements: Text() with { Thousands = true })).ShouldBe(["elements[0].format"]);
        Fields(Layout(elements: Text(content: null))).ShouldBe(["elements[0].content"]);
    }

    [Fact]
    public void Line_NeedsDistinctEndpointsOnPaper()
    {
        var line = new PrintElementV2 { Id = "l", Type = PrintElementTypesV2.Line, X1 = 10, Y1 = 10, X2 = 100, Y2 = 10 };

        Fields(Layout(elements: line)).ShouldBeEmpty();
        Fields(Layout(elements: line with { X2 = null })).ShouldBe(["elements[0].x2"]);
        Fields(Layout(elements: line with { X2 = 10 })).ShouldBe(["elements[0].x2"]);
        Fields(Layout(elements: line with { X2 = 500 })).ShouldBe(["elements[0].x2"]);
    }

    [Fact]
    public void Image_SourceDeterminesRequiredValue()
    {
        var image = new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, X = 10, Y = 10, Width = 30, Height = 30 };

        Fields(Layout(elements: image with { Source = PrintImageSources.Upload, AttachmentId = Guid.CreateVersion7() })).ShouldBeEmpty();
        Fields(Layout(elements: image with { Source = PrintImageSources.Upload })).ShouldBe(["elements[0].attachmentId"]);
        Fields(Layout(elements: image with { Source = PrintImageSources.Url, Url = "https://x.test/a.png" })).ShouldBeEmpty();
        Fields(Layout(elements: image with { Source = PrintImageSources.Url, Url = "ftp://x.test/a.png" })).ShouldBe(["elements[0].url"]);
        Fields(Layout(elements: image with { Source = PrintImageSources.Field, Field = "sys.factory.logo" })).ShouldBeEmpty();
        Fields(Layout(elements: image with { Source = PrintImageSources.Field })).ShouldBe(["elements[0].field"]);
        Fields(Layout(elements: image with { Source = "x" })).ShouldBe(["elements[0].source"]);
    }

    [Fact]
    public void StaticTable_SizesMustMatch()
    {
        var table = new PrintElementV2
        {
            Id = "s",
            Type = PrintElementTypesV2.StaticTable,
            X = 10,
            Y = 10,
            Width = 60,
            Height = 20,
            Rows = 2,
            Cols = 2,
            RowHeights = [10, 10],
            ColWidths = [30, 30],
            Cells = [[new PrintCell { Content = "a" }, new PrintCell()], [new PrintCell(), new PrintCell()]],
        };

        Fields(Layout(elements: table)).ShouldBeEmpty();
        Fields(Layout(elements: table with { ColWidths = [30, 20] })).ShouldBe(["elements[0].colWidths"]);
        Fields(Layout(elements: table with { RowHeights = [10] })).ShouldBe(["elements[0].rowHeights"]);
        Fields(Layout(elements: table with { Cells = [[new PrintCell()]] })).ShouldBe(["elements[0].cells"]);
    }

    [Fact]
    public void Follow_OnlyImageOrQrCodeMayFollowOtherComponents()
    {
        var qr = new PrintElementV2 { Id = "q", Type = PrintElementTypesV2.QrCode, X = 100, Y = 10, Width = 20, Height = 20, Content = "{{code}}", FollowId = "t1" };

        Fields(Layout(elements: [Text(), qr])).ShouldBeEmpty();
        Fields(Layout(elements: [Text() with { FollowId = "q" }, qr])).ShouldBe(["elements[0].followId"]);
        Fields(Layout(elements: [Text(), qr with { FollowId = "q" }])).ShouldBe(["elements[1].followId"]);
        Fields(Layout(elements: [Text(), qr with { FollowId = "missing" }])).ShouldBe(["elements[1].followId"]);

        var image = new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, X = 10, Y = 50, Width = 20, Height = 20, Source = PrintImageSources.Field, Field = "photo", FollowId = "q" };
        Fields(Layout(elements: [Text(), qr, image])).ShouldBe(["elements[2].followId"]);
    }

    [Fact]
    public void MultiImageMode_NeedsAFieldImage()
    {
        var image = new PrintElementV2 { Id = "i", Type = PrintElementTypesV2.Image, X = 10, Y = 50, Width = 20, Height = 20, Source = PrintImageSources.Field, Field = "photos" };

        Fields(Layout(mode: PrintModes.MultiImage, elements: Text())).ShouldBe(["mode"]);
        Fields(Layout(mode: PrintModes.MultiImage, elements: image)).ShouldBeEmpty();
        Fields(Layout(mode: "x", elements: Text())).ShouldBe(["mode"]);
    }
}
