using System.Text;

namespace Platform.Kernel.TenantExport.UnitTests;

public sealed class CsvWriterTests
{
    [Fact]
    public async Task WriteRow_QuotesCellsWithSpecialCharacters()
    {
        using var stream = new MemoryStream();
        await using (var writer = new CsvWriter(stream))
        {
            await writer.WriteRowAsync(["id", "a,b", "say \"hi\"", "line1\nline2", "plain"], CancellationToken.None);
        }

        var bytes = stream.ToArray();
        bytes[..3].ShouldBe([0xEF, 0xBB, 0xBF]);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe("id,\"a,b\",\"say \"\"hi\"\"\",\"line1\nline2\",plain\r\n");
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    [InlineData("=1+1", "=1+1")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    public void Escape_OnlyQuotesWhenNeeded(string input, string expected) => CsvWriter.Escape(input).ShouldBe(expected);
}
