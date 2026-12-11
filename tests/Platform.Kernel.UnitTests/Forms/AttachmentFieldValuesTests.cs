using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.UnitTests.Forms;

/// <summary>自定义附件字段值的保存校验与显示文本（BE-110）。</summary>
public class AttachmentFieldValuesTests
{
    private const string ObjectCode = "basedata.material";
    private static readonly Guid _pdf = Guid.CreateVersion7();
    private static readonly Guid _exe = Guid.CreateVersion7();
    private static readonly Guid _big = Guid.CreateVersion7();
    private static readonly Guid _missing = Guid.CreateVersion7();

    private readonly FakeAttachments _attachments = new(
        new AttachmentInfo(_pdf, ObjectCode, "图纸.PDF", "application/pdf", 1024, false),
        new AttachmentInfo(_exe, ObjectCode, "setup.exe", "application/octet-stream", 1024, false),
        new AttachmentInfo(_big, ObjectCode, "big.pdf", "application/pdf", 3L * 1024 * 1024, false));

    [Fact]
    public async Task Check_WithValidIds_Succeeds()
    {
        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, Fields(), Ext(_pdf), null, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Check_WithoutAttachmentValues_DoesNotCallService()
    {
        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, Fields(), new JsonObject(), null, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _attachments.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Check_WithUnknownId_ReturnsReferenceInvalidOnFieldKey()
    {
        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, Fields(), Ext(_pdf, _missing), null, CancellationToken.None);

        result.Error.FieldErrors.ShouldHaveSingleItem().ShouldBe(FieldError.Validation("ext.drawing", "validation.reference_invalid"));
    }

    [Fact]
    public async Task Check_UnchangedValue_IsNotChecked()
    {
        var stored = Ext(_missing);

        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, Fields(), Ext(_missing), stored, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _attachments.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Check_MoreThanMaxCount_ReturnsMax()
    {
        var fields = Fields(new AttachmentOptions { MaxCount = 1 });

        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, fields, Ext(_pdf, _big), null, CancellationToken.None);

        var error = result.Error.FieldErrors.ShouldHaveSingleItem();
        error.Field.ShouldBe("ext.drawing");
        error.Code.ShouldBe("validation.max");
    }

    [Fact]
    public async Task Check_DuplicateIds_IsRejected()
    {
        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, Fields(), Ext(_pdf, _pdf), null, CancellationToken.None);

        result.Error.FieldErrors.ShouldHaveSingleItem().Code.ShouldBe("validation.option_invalid");
    }

    [Fact]
    public async Task Check_FileTypeOutsideFieldAccept_IsRejectedCaseInsensitively()
    {
        var fields = Fields(new AttachmentOptions { Accept = [".pdf"] });

        (await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, fields, Ext(_pdf), null, CancellationToken.None)).IsSuccess.ShouldBeTrue();
        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, fields, Ext(_exe), null, CancellationToken.None);

        result.Error.FieldErrors.ShouldHaveSingleItem().Code.ShouldBe("validation.attachment_type");
    }

    [Fact]
    public async Task Check_FileLargerThanFieldLimit_IsRejected()
    {
        var fields = Fields(new AttachmentOptions { MaxSizeMb = 2 });

        var result = await AttachmentFieldValues.CheckAsync(_attachments, ObjectCode, fields, Ext(_big), null, CancellationToken.None);

        var error = result.Error.FieldErrors.ShouldHaveSingleItem();
        error.Code.ShouldBe("validation.attachment_size");
        error.Args!["max"].ShouldBe(2);
    }

    [Fact]
    public async Task Display_ReturnsFileNamesInStoredOrder_SkippingMissing()
    {
        var display = await AttachmentFieldValues.DisplayAsync(_attachments, Fields(), Ext(_big, _missing, _pdf), CancellationToken.None);

        display.ShouldContainKey("ext.drawing");
        display["ext.drawing"].EnumerateArray().Select(item => item.GetString()).ShouldBe(["big.pdf", "图纸.PDF"]);
    }

    [Fact]
    public async Task Display_WithoutValues_ReturnsEmptyWithoutCallingService()
    {
        var display = await AttachmentFieldValues.DisplayAsync(_attachments, Fields(), new JsonObject(), CancellationToken.None);

        display.ShouldBeEmpty();
        _attachments.Calls.ShouldBe(0);
    }

    private static JsonObject Ext(params Guid[] ids) => new() { ["drawing"] = new JsonArray([.. ids.Select(id => (JsonNode)id.ToString())]) };

    private static ObjectFieldSet Fields(AttachmentOptions? options = null) =>
        new(ObjectCode, "1", [new ObjectField { Key = "ext.drawing", Source = FieldSource.Custom, Type = FieldType.Attachment, Label = "图纸", Attachment = options }]);

    private sealed class FakeAttachments(params AttachmentInfo[] infos) : IAttachmentService
    {
        private readonly Dictionary<Guid, AttachmentInfo> _infos = infos.ToDictionary(info => info.Id);

        public int Calls { get; private set; }

        public Task<Result> CheckAsync(string objectCode, string fieldKey, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(ids.All(_infos.ContainsKey)
                ? Result.Ok()
                : AppError.Validation(FieldError.Validation(fieldKey, "validation.reference_invalid")));
        }

        public Task<IReadOnlyDictionary<Guid, AttachmentInfo>> GetInfosAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyDictionary<Guid, AttachmentInfo>>(
                ids.Where(_infos.ContainsKey).ToDictionary(id => id, id => _infos[id]));
        }
    }
}
