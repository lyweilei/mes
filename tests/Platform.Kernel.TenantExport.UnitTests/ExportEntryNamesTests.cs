namespace Platform.Kernel.TenantExport.UnitTests;

public sealed class ExportEntryNamesTests
{
    [Theory]
    [InlineData("../../etc/passwd", "_.._etc_passwd")]
    [InlineData("a/b\\c.pdf", "a_b_c.pdf")]
    [InlineData("图纸 01.dwg", "图纸_01.dwg")]
    [InlineData("...hidden", "hidden")]
    [InlineData("", "_")]
    public void Safe_RemovesPathCharacters(string input, string expected) => ExportEntryNames.Safe(input).ShouldBe(expected);

    [Fact]
    public void Safe_LongNames_KeepExtension()
    {
        var name = new string('a', 300) + ".pdf";
        var safe = ExportEntryNames.Safe(name);
        safe.Length.ShouldBe(120);
        safe.ShouldEndWith(".pdf");
    }

    [Fact]
    public void Attachment_EntryIsInsideAttachmentsFolder()
    {
        var id = Guid.CreateVersion7();
        var entry = ExportEntryNames.Attachment("basedata.material", id, "../x.png");
        entry.ShouldBe($"attachments/basedata.material/{id:N}__x.png");
        entry.ShouldNotContain("../");
    }
}
