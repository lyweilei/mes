using System.Net;

namespace Platform.Kernel.Printing.UnitTests;

/// <summary>图片地址来源的 SSRF 防护（BE-324）。</summary>
public sealed class PrintImageFetcherTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("1.1.1.1", true)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fd12:3456::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    public void IsPublicAddress_RejectsInternalRanges(string address, bool expected) =>
        PrintImageFetcher.IsPublicAddress(IPAddress.Parse(address)).ShouldBe(expected);

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/a.png")]
    [InlineData("gopher://example.com/")]
    [InlineData("not a url")]
    [InlineData("https://user:pass@example.com/a.png")]
    [InlineData("http://127.0.0.1/a.png")]
    [InlineData("http://[::1]/a.png")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.5:8080/a.png")]
    public async Task Fetch_RejectsUnsafeUrls_WithoutThrowing(string url)
    {
        using var fetcher = new PrintImageFetcher();

        (await fetcher.FetchAsync(url, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public void LooksLikeImage_RecognizesCommonFormatsAndRejectsOthers()
    {
        PrintImageFetcher.LooksLikeImage([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0]).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage("GIF89a.."u8).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage("RIFF\0\0\0\0WEBPVP8 "u8).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage("<svg xmlns='http://www.w3.org/2000/svg'/>"u8).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage("<?xml version='1.0'?><svg/>"u8).ShouldBeTrue();
        PrintImageFetcher.LooksLikeImage("<html><body>hi</body></html>"u8).ShouldBeFalse();
        PrintImageFetcher.LooksLikeImage("%PDF-1.7 ......"u8).ShouldBeFalse();
        PrintImageFetcher.LooksLikeImage("short"u8).ShouldBeFalse();
    }
}
