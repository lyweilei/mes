namespace Platform.Kernel.Printing.UnitTests;

public sealed class BarcodeSvgTests
{
    [Fact]
    public void QrCode_ProducesSquareViewBox()
    {
        var svg = BarcodeSvg.QrCode("MAT-0001");

        svg.ShouldStartWith("<svg");
        var viewBox = System.Text.RegularExpressions.Regex.Match(svg, "viewBox=\"0 0 (\\d+) (\\d+)\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        viewBox.Groups[1].Value.ShouldBe(viewBox.Groups[2].Value);
    }

    [Fact]
    public void QrCode_AcceptsChinese() => BarcodeSvg.QrCode("物料 六角螺栓").ShouldContain("<path");

    [Fact]
    public void Code128_RejectsNonAscii() =>
        Should.Throw<BarcodeContentException>(() => BarcodeSvg.Code128("物料", 0.2));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_Rejected(string content)
    {
        Should.Throw<BarcodeContentException>(() => BarcodeSvg.QrCode(content));
        Should.Throw<BarcodeContentException>(() => BarcodeSvg.Code128(content, 0.2));
    }

    [Fact]
    public void Code128_ViewBoxHeightFollowsRequestedRatio()
    {
        var narrow = BarcodeSvg.Code128("ABC-123", 0.1);
        var tall = BarcodeSvg.Code128("ABC-123", 0.4);

        var heightOf = (string svg) => double.Parse(
            System.Text.RegularExpressions.Regex.Match(svg, "viewBox=\"0 0 \\d+ ([0-9.]+)\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        heightOf(tall).ShouldBeGreaterThan(heightOf(narrow) * 3);
    }
}
