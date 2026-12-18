using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.UnitTests.Records;

/// <summary>选择器子表（契约 §4.4）的读行、校验、按 id 对比应用与输出。</summary>
public class PickerRowsTests
{
    private static readonly Guid _a = Guid.CreateVersion7();
    private static readonly Guid _b = Guid.CreateVersion7();
    private static readonly Guid _c = Guid.CreateVersion7();

    private static readonly PickerRows<Row> _rows = new(
        "reportUsers", "userId", "basedata.process_user", row => row.Id, row => row.Target, row => row.Ext, (row, target, ext) => row.Change(target, ext));

    private static readonly ObjectFieldSet _noFields = new("basedata.process_user", "r1", []);

    private static ObjectFieldSet WithTarget() => new(
        "basedata.process_user",
        "r1",
        [new ObjectField { Key = "userId", Source = FieldSource.System, Type = FieldType.Reference }]);

    private static RecordServiceDependencies Dependencies() =>
        new(null!, null!, null!, null!, [], new NoAttachments(), null!, null!, TimeProvider.System, []);

    private static Dictionary<string, JsonElement> Submit(string json) =>
        new() { ["reportUsers"] = JsonDocument.Parse(json).RootElement.Clone() };

    [Fact]
    public void IsSubmitted_DistinguishesMissingAndNull()
    {
        _rows.IsSubmitted(new Dictionary<string, JsonElement>()).ShouldBeFalse();
        _rows.IsSubmitted(Submit("null")).ShouldBeFalse();
        _rows.IsSubmitted(Submit("[]")).ShouldBeTrue();
    }

    [Fact]
    public async Task Read_NotSubmitted_ReturnsEmpty()
    {
        var result = await _rows.ReadAsync(Dependencies(), new Dictionary<string, JsonElement>(), [], _noFields, CancellationToken.None);

        result.Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task Read_NewAndExistingRows_ResolveTargetAndKeepStoredExt()
    {
        var existing = new Row(Guid.CreateVersion7(), _a, new JsonObject { ["note"] = "旧" });
        var values = Submit($$"""[{"id":"{{existing.Id}}","userId":"{{_b}}"},{"userId":"{{_c}}"},{"id":"{{existing.Id}}"}]""");

        var result = await _rows.ReadAsync(Dependencies(), values, [existing], _noFields, CancellationToken.None);

        var drafts = result.Value;
        drafts.Count.ShouldBe(3);
        drafts[0].ShouldSatisfyAllConditions(
            draft => draft.Index.ShouldBe(0),
            draft => draft.Id.ShouldBe(existing.Id),
            draft => draft.TargetId.ShouldBe(_b),
            draft => draft.Ext["note"]!.GetValue<string>().ShouldBe("旧"));
        drafts[1].ShouldSatisfyAllConditions(
            draft => draft.Id.ShouldBeNull(),
            draft => draft.TargetId.ShouldBe(_c),
            draft => draft.Ext.Count.ShouldBe(0));
        drafts[2].TargetId.ShouldBe(_a); // 没带目标列的已有行沿用原目标
    }

    [Fact]
    public async Task Read_RowWithoutTargetAndNotExisting_UsesEmptyGuid()
    {
        var result = await _rows.ReadAsync(Dependencies(), Submit("""[{}]"""), [], _noFields, CancellationToken.None);

        result.Value.Single().TargetId.ShouldBe(Guid.Empty);
    }

    [Fact]
    public void Validate_UnknownOrEmptyTarget_ReturnsReferenceInvalidOnRowPath()
    {
        var drafts = new[] { new PickerRowDraft(0, null, _a, []), new PickerRowDraft(1, null, Guid.Empty, []) };
        var found = new Dictionary<Guid, PickerTarget> { [_a] = new("甲", "甲", true) };

        var result = _rows.Validate(drafts, new Dictionary<Guid, Guid>(), found);

        result.Error.FieldErrors.ShouldHaveSingleItem().ShouldBe(FieldError.Validation("reportUsers[1].userId", "validation.reference_invalid"));
    }

    [Fact]
    public void Validate_DuplicatedTarget_ReturnsDuplicated()
    {
        var drafts = new[] { new PickerRowDraft(0, null, _a, []), new PickerRowDraft(1, null, _a, []) };
        var found = new Dictionary<Guid, PickerTarget> { [_a] = new("甲", "甲", true) };

        var result = _rows.Validate(drafts, new Dictionary<Guid, Guid>(), found);

        result.Error.FieldErrors.ShouldHaveSingleItem().ShouldBe(FieldError.Validation("reportUsers[1].userId", "validation.duplicated"));
    }

    [Fact]
    public void Validate_DisabledTarget_RejectedWhenNewOrChanged_AllowedWhenUnchanged()
    {
        var rowId = Guid.CreateVersion7();
        var found = new Dictionary<Guid, PickerTarget> { [_a] = new("甲", "甲", false), [_b] = new("乙", "乙", false) };

        var added = _rows.Validate([new PickerRowDraft(0, null, _a, [])], new Dictionary<Guid, Guid>(), found);
        added.Error.Code.ShouldBe(CommonErrors.RecordDisabled);
        added.Error.Args!["name"].ShouldBe("甲");

        var changed = _rows.Validate([new PickerRowDraft(0, rowId, _b, [])], new Dictionary<Guid, Guid> { [rowId] = _a }, found);
        changed.Error.Code.ShouldBe(CommonErrors.RecordDisabled);

        var unchanged = _rows.Validate([new PickerRowDraft(0, rowId, _a, [])], new Dictionary<Guid, Guid> { [rowId] = _a }, found);
        unchanged.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Apply_RemovesMissingRows_ChangesKeptRows_AddsNewRows()
    {
        var kept = new Row(Guid.CreateVersion7(), _a, []);
        var removed = new Row(Guid.CreateVersion7(), _b, []);
        var added = new List<Row>();
        var deleted = new List<Row>();
        var drafts = new[]
        {
            new PickerRowDraft(0, kept.Id, _c, new JsonObject { ["note"] = "新" }),
            new PickerRowDraft(1, null, _b, []),
        };

        _rows.Apply(drafts, [kept, removed], (target, ext) => new Row(Guid.CreateVersion7(), target, ext), added.Add, deleted.Add);

        deleted.ShouldBe([removed]);
        kept.Target.ShouldBe(_c);
        kept.Ext["note"]!.GetValue<string>().ShouldBe("新");
        added.Single().Target.ShouldBe(_b);
    }

    [Fact]
    public void Apply_EmptyDrafts_RemovesAllExistingRows()
    {
        var row = new Row(Guid.CreateVersion7(), _a, []);
        var deleted = new List<Row>();

        _rows.Apply([], [row], (target, ext) => new Row(Guid.CreateVersion7(), target, ext), _ => { }, deleted.Add);

        deleted.ShouldBe([row]);
    }

    [Fact]
    public void Values_HidesTargetColumnWhenFieldNotVisible()
    {
        var row = new Row(Guid.CreateVersion7(), _a, []);

        _rows.Values(row, WithTarget()).ShouldContainKey("userId");
        _rows.Values(row, _noFields).ShouldNotContainKey("userId");
    }

    [Fact]
    public void Previous_IsOrderedByRowId()
    {
        var first = new Row(Guid.Parse("00000000-0000-7000-8000-000000000001"), _a, []);
        var second = new Row(Guid.Parse("00000000-0000-7000-8000-000000000002"), _b, []);

        var previous = _rows.Previous([second, first], WithTarget());

        previous.Select(pair => pair.Key).ShouldBe([first.Id, second.Id]);
    }

    [Fact]
    public async Task Write_OutputsRowsWithDisplayAndEnabledAttrs()
    {
        var row = new Row(Guid.CreateVersion7(), _a, []);
        var gone = new Row(Guid.CreateVersion7(), _b, []);
        var output = new RecordDetailOutput([]);
        var targets = new Dictionary<Guid, PickerTarget> { [_a] = new("张三", "张三", false) };

        await _rows.WriteAsync(Dependencies(), [row, gone], WithTarget(), targets, output, CancellationToken.None);

        var written = output.Values["reportUsers"].EnumerateArray().ToList();
        written.Count.ShouldBe(2);
        output.Display["reportUsers"][row.Id.ToString("D")]["userId"].GetString().ShouldBe("张三");
        output.Attrs["reportUsers"][row.Id.ToString("D")]["userId"]["isEnabled"].GetBoolean().ShouldBeFalse();
        output.Display["reportUsers"].ShouldNotContainKey(gone.Id.ToString("D")); // 目标已不存在：不输出显示名
    }

    [Fact]
    public async Task Write_NoDisplayNeeded_LeavesDisplayAndAttrsEmpty()
    {
        var output = new RecordDetailOutput([]);

        await _rows.WriteAsync(Dependencies(), [new Row(Guid.CreateVersion7(), _a, [])], _noFields, new Dictionary<Guid, PickerTarget>(), output, CancellationToken.None);

        output.Values["reportUsers"].GetArrayLength().ShouldBe(1);
        output.Display.ShouldBeEmpty();
        output.Attrs.ShouldBeEmpty();
    }

    private sealed class Row(Guid id, Guid target, JsonObject ext)
    {
        public Guid Id { get; } = id;

        public Guid Target { get; private set; } = target;

        public JsonObject Ext { get; private set; } = ext;

        public void Change(Guid newTarget, JsonObject newExt)
        {
            Target = newTarget;
            Ext = newExt;
        }
    }

    private sealed class NoAttachments : IAttachmentService
    {
        public Task<Result> CheckAsync(string objectCode, string fieldKey, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => Task.FromResult(Result.Ok());

        public Task<IReadOnlyDictionary<Guid, AttachmentInfo>> GetInfosAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, AttachmentInfo>>(new Dictionary<Guid, AttachmentInfo>());
    }
}
