using System.Text.Json.Nodes;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>模板版面存取、导入导出处理与预览示例数据（BE-325）。</summary>
public sealed class PrintTemplateDocumentTests
{
    private static PrintLayoutV2 V2() => new()
    {
        Paper = new PrintPaperV2 { Size = PrintPaperPresets.Custom, WidthMm = 60, HeightMm = 40 },
        Elements =
        [
            new PrintElementV2 { Id = "a", Type = PrintElementTypesV2.Text, X = 2, Y = 2, Width = 30, Height = 6, Content = "{{code}}" },
            new PrintElementV2 { Id = "b", Type = PrintElementTypesV2.Image, X = 2, Y = 10, Width = 20, Height = 20, Source = PrintImageSources.Upload, AttachmentId = Guid.CreateVersion7() },
        ],
    };

    [Fact]
    public void Read_V2Json_RoundTrips()
    {
        var stored = PrintLayoutDocument.Read(PrintLayoutDocument.Serialize(V2()));

        stored.IsLegacy.ShouldBeFalse();
        stored.V2!.Elements.Select(element => element.Id).ShouldBe(["a", "b"]);
        stored.V2.Version.ShouldBe(PrintLayoutV2.CurrentVersion);
    }

    [Fact]
    public void Read_V1Json_UpgradesWhenPossible()
    {
        var v1 = new PrintLayout
        {
            Paper = new PrintPaper { Size = PrintPaperSizes.Custom, WidthMm = 60, HeightMm = 40, MarginMm = 2 },
            Elements = [new PrintElement { Id = "n", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 0, Y = 0, Width = 40, FieldKey = "name" }],
        };

        var stored = PrintLayoutDocument.Read(PrintLayoutDocument.Serialize(v1));

        stored.IsLegacy.ShouldBeFalse();
        stored.V2!.Elements.Count.ShouldBe(1);
    }

    [Fact]
    public void Read_V1WithBarcode_StaysLegacyAsIs()
    {
        var v1 = new PrintLayout
        {
            Paper = new PrintPaper { Size = PrintPaperSizes.Custom, WidthMm = 60, HeightMm = 40, MarginMm = 2 },
            Elements = [new PrintElement { Id = "c", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 0, Width = 40, Height = 10, BarcodeFormat = PrintBarcodeFormats.Code128, Text = "{{code}}" }],
        };

        var stored = PrintLayoutDocument.Read(PrintLayoutDocument.Serialize(v1));

        stored.IsLegacy.ShouldBeTrue();
        stored.Legacy!.Elements.Single().Id.ShouldBe("c");
        stored.Reason.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"version\":2}")]
    public void Read_Garbage_IsNeitherV2NorLegacy(string json)
    {
        var stored = PrintLayoutDocument.Read(json);

        stored.V2.ShouldBeNull();
        stored.Legacy.ShouldBeNull();
    }

    [Fact]
    public void WithoutAttachments_DropsUploadReferences()
    {
        var result = PrintTemplateService.WithoutAttachments(V2());

        result.Elements.ShouldAllBe(element => element.AttachmentId == null);
        result.Elements.Count.ShouldBe(2);
    }

    [Fact]
    public void Renumbered_AssignsFreshSequentialIds()
    {
        var layout = V2() with { Elements = [.. V2().Elements.Select(element => element with { Id = "evil\"id" })] };

        PrintTemplateService.Renumbered(layout).Elements.Select(element => element.Id).ShouldBe(["e1", "e2"]);
    }

    [Fact]
    public void Renumbered_RemapsFollowReferencesToTheNewIds()
    {
        var layout = V2() with
        {
            Elements =
            [
                V2().Elements[0] with { Id = "text-a", FollowId = null },
                V2().Elements[1] with { Id = "qr-b", FollowId = "text-a" },
            ],
        };

        var result = PrintTemplateService.Renumbered(layout).Elements;

        result[1].FollowId.ShouldBe(result[0].Id);
    }

    [Fact]
    public void Renumbered_KeepsDanglingFollowReferenceSoValidationStillRejectsIt()
    {
        var layout = V2() with { Elements = [V2().Elements[0] with { Id = "a", FollowId = "missing" }, V2().Elements[1]] };

        PrintTemplateService.Renumbered(layout).Elements[0].FollowId.ShouldBe("missing");
    }

    [Fact]
    public void SampleData_UsesGivenValuesAndFallsBackToPlaceholders()
    {
        var printObject = new PrintObjectDefinition("t.o") { Details = [new PrintDetailDefinition("lines")] };
        var layout = new PrintLayoutV2
        {
            Paper = new PrintPaperV2 { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 },
            Footer = new PrintHeaderFooter { HeightMm = 8, Center = "{{sys.page}} {{footerKey}}" },
            Elements =
            [
                new PrintElementV2 { Id = "t", Type = PrintElementTypesV2.Text, X = 10, Y = 10, Width = 50, Height = 6, Content = "{{code}} {{name}} {{sys.date}}" },
                new PrintElementV2
                {
                    Id = "d", Type = PrintElementTypesV2.DynamicTable, X = 10, Y = 30, Width = 100, Height = 10, DataSource = "lines",
                    Columns = [new PrintColumn { Title = "品名", Content = "{{item}}" }],
                },
            ],
        };

        var record = SampleData.Build(layout, printObject, new Dictionary<string, string?> { ["code"] = "WO-1" });

        record.Values["code"].ShouldBe("WO-1");
        record.Values["name"].ShouldBe("[name]");
        record.Values["footerKey"].ShouldBe("[footerKey]");
        record.Values.ContainsKey("sys.date").ShouldBeFalse();
        record.Details["lines"].Count.ShouldBe(SampleData.DetailRows);
        record.Details["lines"][0]["item"].ShouldBe("[item]");
    }

    [Fact]
    public void SampleData_GivenDetailRows_AreUsedAsIs()
    {
        var printObject = new PrintObjectDefinition("t.o") { Details = [new PrintDetailDefinition("lines")] };
        var layout = new PrintLayoutV2
        {
            Paper = new PrintPaperV2 { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 },
            Elements = [new PrintElementV2 { Id = "d", Type = PrintElementTypesV2.DynamicTable, X = 10, Y = 30, Width = 100, Height = 10, DataSource = "lines", Columns = [new PrintColumn { Title = "品名", Content = "{{item}}" }] }],
        };
        var rows = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>
        {
            ["lines"] = [new Dictionary<string, string?> { ["item"] = "螺栓" }],
        };

        SampleData.Build(layout, printObject, null, rows).Details["lines"].Count.ShouldBe(1);
    }

    [Fact]
    public void LayoutJson_ToNode_IsParsable()
    {
        PrintLayoutDocument.ToNode(PrintLayoutDocument.Serialize(V2())).ShouldBeOfType<JsonObject>();
    }
}
