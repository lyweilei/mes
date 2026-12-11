using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;

namespace Platform.Kernel.Attachments.UnitTests;

/// <summary>附件申请的校验与规整（BE-109）。</summary>
public class AttachmentRulesTests
{
    private static readonly AttachmentObjectDefinition _material = new("basedata.material", "basedata.material.view", "basedata.material.update");

    [Theory]
    [InlineData("图纸.pdf", "图纸.pdf")]
    [InlineData("C:\\temp\\a\\图纸.PDF", "图纸.PDF")]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("  a\u0000b\n.pdf ", "ab.pdf")]
    public void SanitizeFileName_RemovesPathAndControlCharacters(string input, string expected) =>
        AttachmentRules.SanitizeFileName(input).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/")]
    public void SanitizeFileName_EmptyResult_ReturnsNull(string? input) => AttachmentRules.SanitizeFileName(input).ShouldBeNull();

    [Theory]
    [InlineData("a.PDF", ".pdf")]
    [InlineData("a.tar.gz", ".gz")]
    [InlineData("noext", "")]
    [InlineData(".hidden", "")]
    [InlineData("trailing.", "")]
    public void ExtensionOf_IsLowerCaseWithDot(string name, string expected) => AttachmentRules.ExtensionOf(name).ShouldBe(expected);

    [Fact]
    public void ResolveContentType_ImagesFollowExtensionNotDeclaredType()
    {
        AttachmentRules.ResolveContentType(".png", "text/html").ShouldBe("image/png");
        AttachmentRules.ResolveContentType(".pdf", null).ShouldBe("application/pdf");
        AttachmentRules.ResolveContentType(".dwg", "application/acad").ShouldBe("application/acad");
        AttachmentRules.ResolveContentType(".dwg", "bad type;x").ShouldBe("application/octet-stream");
        AttachmentRules.ResolveContentType(".dwg", null).ShouldBe("application/octet-stream");
    }

    [Fact]
    public void IsImage_OnlyRasterImages()
    {
        AttachmentRules.IsImage(".jpg").ShouldBeTrue();
        AttachmentRules.IsImage(".svg").ShouldBeFalse();
        AttachmentRules.IsImage(".pdf").ShouldBeFalse();
    }

    [Fact]
    public void Validate_AcceptsAllowedTypeWithinLimit() =>
        AttachmentRules.Validate(_material, "a.pdf", ".pdf", 20 * AttachmentRules.BytesPerMb).ShouldBeNull();

    [Fact]
    public void Validate_RejectsTooLarge()
    {
        var error = AttachmentRules.Validate(_material, "a.pdf", ".pdf", (20 * AttachmentRules.BytesPerMb) + 1).ShouldNotBeNull();

        error.Code.ShouldBe(AttachmentErrors.TooLarge);
        error.Args["max"].ShouldBe(20);
    }

    [Theory]
    [InlineData("a.exe", ".exe")]
    [InlineData("a.html", ".html")]
    [InlineData("a.svg", ".svg")]
    [InlineData("noext", "")]
    public void Validate_RejectsTypesOutsideAllowList(string name, string extension) =>
        AttachmentRules.Validate(_material, name, extension, 10).ShouldNotBeNull().Code.ShouldBe(AttachmentErrors.TypeNotAllowed);

    [Fact]
    public void Validate_ObjectConfigOverridesDefaults()
    {
        var strict = _material with { Accept = [".pdf"], MaxSizeMb = 1 };

        AttachmentRules.Validate(strict, "a.png", ".png", 10).ShouldNotBeNull().Code.ShouldBe(AttachmentErrors.TypeNotAllowed);
        AttachmentRules.Validate(strict, "a.PDF", ".PDF", 2 * AttachmentRules.BytesPerMb).ShouldNotBeNull().Code.ShouldBe(AttachmentErrors.TooLarge);
        AttachmentRules.Validate(strict, "a.pdf", ".pdf", AttachmentRules.BytesPerMb).ShouldBeNull();
    }

    [Fact]
    public void Validate_MissingNameAndBadSize_ReportFieldErrors()
    {
        var error = AttachmentRules.Validate(_material, null, "", 0).ShouldNotBeNull();

        error.FieldErrors.Select(item => $"{item.Field}:{item.Code}").ShouldBe(["fileName:validation.required", "size:validation.min"]);
        AttachmentRules.Validate(_material, "a.pdf", ".pdf", null).ShouldNotBeNull().FieldErrors.Single().Field.ShouldBe("size");
    }

    [Fact]
    public void ContentDisposition_EncodesNonAsciiAndQuotes()
    {
        var header = S3ObjectStorage.ContentDisposition(false, "图纸\"1\".pdf");

        header.ShouldStartWith("attachment; filename=\"");
        header.ShouldContain("filename*=UTF-8''%E5%9B%BE%E7%BA%B8%221%22.pdf");
        header.Split("filename*")[0].ShouldNotContain("图");
        S3ObjectStorage.ContentDisposition(true, "a.png").ShouldStartWith("inline;");
    }
}
