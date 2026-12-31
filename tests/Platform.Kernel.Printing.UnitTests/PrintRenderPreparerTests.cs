using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.Printing;
using Shouldly;

namespace Platform.Kernel.Printing.UnitTests;

public sealed class PrintRenderPreparerTests
{
    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static PrintLayoutV2 Layout(params PrintElementV2[] elements) => new()
    {
        Paper = new PrintPaperV2 { Size = PrintPaperPresets.A4, WidthMm = 210, HeightMm = 297 },
        Elements = [.. elements],
    };

    private static PrintRenderPreparer Preparer(FakeReader reader) =>
        new(reader, new FakeSystemInfo(), new PrintImageFetcher(), Options.Create(new PrintOptions()), TimeProvider.System);

    [Fact]
    public async Task UploadImage_ReadsOnlyFromTheTemplateImageObject()
    {
        var reader = new FakeReader();
        var id = Guid.CreateVersion7();
        var layout = Layout(new PrintElementV2 { Id = "e1", Type = PrintElementTypesV2.Image, Source = PrintImageSources.Upload, AttachmentId = id });

        await Preparer(reader).PrepareAsync(layout, [new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?>())], CancellationToken.None);

        // 用户直接提交的附件 ID 必须限定在模板图片对象内，否则能读到别的单据的附件
        reader.Calls.ShouldContain(call => call.ObjectCode == PrintImageAttachment.ObjectCode && call.Ids.Contains(id));
        reader.Calls.ShouldNotContain(call => call.ObjectCode == null && call.Ids.Contains(id));
    }

    [Fact]
    public async Task FieldImage_ComesFromRecordDataWithoutObjectRestriction()
    {
        var reader = new FakeReader();
        var id = Guid.CreateVersion7();
        var layout = Layout(new PrintElementV2 { Id = "e1", Type = PrintElementTypesV2.Image, Source = PrintImageSources.Field, Field = "photo" });
        var record = new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?>())
        {
            Attachments = new Dictionary<string, IReadOnlyList<Guid>> { ["photo"] = [id] },
        };

        var context = await Preparer(reader).PrepareAsync(layout, [record], CancellationToken.None);

        reader.Calls.ShouldContain(call => call.ObjectCode == null && call.Ids.Contains(id));
        context.Images.ShouldContainKey(PrintRenderContext.ImageKey(0, "e1", 1));
    }

    [Fact]
    public async Task MainSourceTable_ImageColumn_UsesTheMainRecordAttachments()
    {
        var reader = new FakeReader();
        var id = Guid.CreateVersion7();
        var table = new PrintElementV2
        {
            Id = "t1",
            Type = PrintElementTypesV2.DynamicTable,
            DataSource = PrintDataSources.Main,
            Columns = [new PrintColumn { Title = "照片", Content = "{{photo}}", Format = PrintFormats.Image }],
        };
        var record = new PrintRecord(Guid.CreateVersion7(), new Dictionary<string, string?>())
        {
            Attachments = new Dictionary<string, IReadOnlyList<Guid>> { ["photo"] = [id] },
        };

        var context = await Preparer(reader).PrepareAsync(Layout(table), [record], CancellationToken.None);

        context.Images.ShouldContainKey(PrintRenderContext.CellImageKey(0, "t1", 0, 0));
    }

    private sealed record Call(IReadOnlyCollection<Guid> Ids, string? ObjectCode);

    private sealed class FakeReader : IAttachmentContentReader
    {
        public List<Call> Calls { get; } = [];

        public Task<IReadOnlyDictionary<Guid, byte[]>> ReadImagesAsync(IReadOnlyCollection<Guid> ids, string? objectCode, long maxBytesEach, CancellationToken cancellationToken)
        {
            Calls.Add(new Call(ids, objectCode));
            return Task.FromResult<IReadOnlyDictionary<Guid, byte[]>>(ids.ToDictionary(id => id, _ => _png));
        }
    }

    private sealed class FakeSystemInfo : IPrintSystemInfoProvider
    {
        public Task<PrintSystemInfo> GetAsync(CancellationToken cancellationToken) => Task.FromResult(PrintSystemInfo.Empty);
    }
}
