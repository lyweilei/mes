using BuildingBlocks.Errors;
using Platform.Kernel.Metadata.Domain;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Metadata.UnitTests;

/// <summary>自定义字段定义的领域规则（F-K01）：编码 / 类型不可改、选项只能停用、删除只做标记。</summary>
public class FieldDefinitionTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8));
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_WithValidText_SetsPropertiesAndKey()
    {
        var field = Create("customer_part_no", FieldType.Text, Spec() with { Filterable = true, Help = "  客户图纸上的料号 " }).Value;

        field.Code.ShouldBe("customer_part_no");
        field.Key.ShouldBe("ext.customer_part_no");
        field.BusinessObjectCode.ShouldBe("basedata.material");
        field.Type.ShouldBe(FieldType.Text);
        field.Name.ShouldBe("客户料号");
        field.Help.ShouldBe("客户图纸上的料号");
        field.IsFilterable.ShouldBeTrue();
        field.IsListVisible.ShouldBeTrue();
        field.IsExportable.ShouldBeTrue();
        field.IsDeleted.ShouldBeFalse();
        field.CreatedAt.ShouldBe(_now);
        field.CreatedBy.ShouldBe(_user);
        field.UpdatedAt.ShouldBe(_now);
    }

    [Fact]
    public void Create_WithoutCodeTypeAndName_ReturnsValidationErrorsForEach()
    {
        var result = FieldDefinition.Create("basedata.material", null, null, null, _ => false, new CustomFieldSpec(), _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(CommonErrors.ValidationFailed);
        result.Error.FieldErrors.Select(error => (error.Field, error.Code)).ShouldBe(
            [("code", "validation.required"), ("type", "validation.required")],
            ignoreOrder: true);
    }

    [Fact]
    public void Create_WithUnsupportedType_ReturnsOptionInvalidOnType()
    {
        var result = Create("calc", FieldType.Formula, Spec());

        result.Error.FieldErrors.ShouldHaveSingleItem().ShouldBe(FieldError.Validation("type", "validation.option_invalid"));
    }

    [Fact]
    public void Create_Reference_RequiresKnownTarget()
    {
        Create("owner", FieldType.Reference, Spec()).Error.FieldErrors.ShouldHaveSingleItem()
            .ShouldBe(FieldError.Validation("referenceObject", "validation.required"));
        Create("owner", FieldType.Reference, Spec(), "basedata.unknown").Error.FieldErrors.ShouldHaveSingleItem()
            .ShouldBe(FieldError.Validation("referenceObject", "validation.option_invalid"));

        var field = Create("owner", FieldType.Reference, Spec(), "basedata.unit").Value;
        field.ReferenceObject.ShouldBe("basedata.unit");
    }

    [Fact]
    public void Create_ReferenceObjectOnNonReference_IsRejected() =>
        Create("note", FieldType.Text, Spec(), "basedata.unit").IsFailure.ShouldBeTrue();

    [Fact]
    public void Create_Attachment_StoresNormalizedOptions()
    {
        var field = Create("drawing", FieldType.Attachment, Spec() with
        {
            Attachment = new AttachmentOptions { MaxCount = 3, MaxSizeMb = 50, Accept = [".pdf", ".dwg", ".pdf"] },
        }).Value;

        field.Attachment.ShouldNotBeNull();
        field.Attachment.MaxCount.ShouldBe(3);
        field.Attachment.MaxSizeMb.ShouldBe(50);
        field.Attachment.Accept.ShouldBe([".pdf", ".dwg"]);
        field.ToObjectField().Attachment.ShouldBe(field.Attachment);
    }

    [Fact]
    public void Create_AttachmentWithoutOptions_IsAllowedAndKeepsNone()
    {
        Create("drawing", FieldType.Attachment, Spec()).Value.Attachment.ShouldBeNull();
        Create("drawing", FieldType.Attachment, Spec() with { Attachment = new AttachmentOptions() }).Value.Attachment.ShouldBeNull();
    }

    [Fact]
    public void Create_AttachmentOptions_AreRangeChecked()
    {
        var result = Create("drawing", FieldType.Attachment, Spec() with
        {
            Attachment = new AttachmentOptions { MaxCount = 0, MaxSizeMb = 201, Accept = ["pdf", ".exe!"] },
        });

        result.Error.FieldErrors.Select(error => (error.Field, error.Code)).ShouldBe(
            [
                ("attachment.maxCount", "validation.min"),
                ("attachment.maxSizeMb", "validation.max"),
                ("attachment.accept[0]", "validation.pattern"),
                ("attachment.accept[1]", "validation.pattern"),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void Create_Money_AllowsScaleAndKeepsType()
    {
        var field = Create("unit_cost", FieldType.Money, Spec() with { Scale = 2 }).Value;

        field.Type.ShouldBe(FieldType.Money);
        field.Scale.ShouldBe(2);
        field.ToObjectField().Type.ShouldBe(FieldType.Money);
    }

    [Fact]
    public void Create_MoneyScaleOverRange_IsRejected() =>
        Create("unit_cost", FieldType.Money, Spec() with { Scale = 7 }).IsFailure.ShouldBeTrue();

    [Fact]
    public void Create_Image_AcceptsImageExtensionsOnly()
    {
        var ok = Create("photo", FieldType.Image, Spec() with { Attachment = new AttachmentOptions { MaxCount = 3, Accept = [".png", ".jpg"] } });
        var bad = Create("photo", FieldType.Image, Spec() with { Attachment = new AttachmentOptions { Accept = [".pdf"] } });

        ok.IsSuccess.ShouldBeTrue();
        ok.Value.Attachment!.Accept.ShouldBe([".png", ".jpg"]);
        bad.IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Create_AttachmentOptionsOnOtherType_IsRejected() =>
        Create("note", FieldType.Text, Spec() with { Attachment = new AttachmentOptions { MaxCount = 1 } }).IsFailure.ShouldBeTrue();

    [Fact]
    public void Update_Attachment_ReplacesOptions()
    {
        var field = Create("drawing", FieldType.Attachment, Spec() with { Attachment = new AttachmentOptions { MaxCount = 3 } }).Value;

        field.Update(null, Spec() with { Attachment = new AttachmentOptions { MaxCount = 5 } }, _now, _user).IsSuccess.ShouldBeTrue();

        field.Attachment!.MaxCount.ShouldBe(5);
    }

    [Fact]
    public void ToObjectField_MapsToCustomFieldOfContract()
    {
        var field = Create("colors", FieldType.MultiSelect, Spec() with { Options = [Option("red"), Option("blue")] }).Value;

        var objectField = field.ToObjectField();

        objectField.Key.ShouldBe("ext.colors");
        objectField.Source.ShouldBe(FieldSource.Custom);
        objectField.Type.ShouldBe(FieldType.MultiSelect);
        objectField.Label.ShouldBe("客户料号");
        objectField.LabelKey.ShouldBeNull();
        objectField.Options.ShouldNotBeNull().Select(option => option.Value).ShouldBe(["red", "blue"]);
    }

    [Fact]
    public void Update_WithDifferentType_ReturnsTypeImmutable()
    {
        var field = Create("customer_part_no", FieldType.Text, Spec()).Value;

        var result = field.Update(FieldType.Integer, Spec(), _now, _user);

        result.Error.Code.ShouldBe(MetadataErrors.TypeImmutable);
        field.Type.ShouldBe(FieldType.Text);
    }

    [Fact]
    public void Update_WithSameOrOmittedType_ChangesMutableProperties()
    {
        var field = Create("customer_part_no", FieldType.Text, Spec()).Value;
        var later = _now.AddMinutes(5);
        var editor = Guid.CreateVersion7();

        field.Update(FieldType.Text, Spec() with { Name = "客户料号（新）", Filterable = true }, later, editor).IsSuccess.ShouldBeTrue();
        field.Update(null, Spec() with { Name = "客户料号（再改）", Required = true }, later, editor).IsSuccess.ShouldBeTrue();

        field.Name.ShouldBe("客户料号（再改）");
        field.IsRequired.ShouldBeTrue();
        field.IsFilterable.ShouldBeFalse();
        field.Code.ShouldBe("customer_part_no");
        field.UpdatedAt.ShouldBe(later);
        field.UpdatedBy.ShouldBe(editor);
        field.CreatedBy.ShouldBe(_user);
    }

    [Fact]
    public void Update_RemovingExistingOption_ReturnsOptionUndeletable()
    {
        var field = Create("grade", FieldType.Select, Spec() with { Options = [Option("a"), Option("b")] }).Value;

        var result = field.Update(null, Spec() with { Options = [Option("a")] }, _now, _user);

        result.Error.Code.ShouldBe(MetadataErrors.OptionUndeletable);
        result.Error.Args["option"].ShouldBe("B");
    }

    [Fact]
    public void Update_DisablingAndAddingOptions_Succeeds()
    {
        var field = Create("grade", FieldType.Select, Spec() with { Options = [Option("a"), Option("b")] }).Value;

        var result = field.Update(null, Spec() with { Options = [Option("a"), Option("b") with { Disabled = true }, Option("c")] }, _now, _user);

        result.IsSuccess.ShouldBeTrue();
        field.Options.ShouldNotBeNull().Select(option => (option.Value, option.Disabled)).ShouldBe([("a", null), ("b", true), ("c", null)]);
    }

    [Fact]
    public void Delete_MarksDeletedAndKeepsDefinition()
    {
        var field = Create("customer_part_no", FieldType.Text, Spec()).Value;
        var later = _now.AddDays(1);

        field.Delete(later, _user);

        field.IsDeleted.ShouldBeTrue();
        field.Status.ShouldBe(FieldDefinition.StatusDeleted);
        field.DeletedAt.ShouldBe(later);
        field.UpdatedAt.ShouldBe(later);
        field.Code.ShouldBe("customer_part_no");
    }

    internal static Result<FieldDefinition> Create(string code, FieldType type, CustomFieldSpec spec, string? referenceObject = null) =>
        FieldDefinition.Create("basedata.material", code, type, referenceObject, target => target == "basedata.unit", spec, _now, _user);

    internal static CustomFieldSpec Spec() => new() { Name = "客户料号" };

    internal static FieldOption Option(string value) => new() { Value = value, Label = value.ToUpperInvariant() };
}
