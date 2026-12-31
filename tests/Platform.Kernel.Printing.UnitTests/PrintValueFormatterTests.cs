namespace Platform.Kernel.Printing.UnitTests;

/// <summary>v2 展示格式（方案 §4.4）：数字、千分位、中文大写、日期。</summary>
public sealed class PrintValueFormatterTests
{
    private static readonly TimeZoneInfo _shanghai = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");

    [Theory]
    [InlineData("1234567.8900", "1,234,567.8900")]
    [InlineData("-1234.5", "-1,234.5")]
    [InlineData("999", "999")]
    [InlineData("1000", "1,000")]
    public void Group_InsertsCommasInIntegerPartOnly(string input, string expected) => PrintValueFormatter.Group(input).ShouldBe(expected);

    [Theory]
    [InlineData("12.345", 2, "12.35")]
    [InlineData("-12.345", 2, "-12.35")]
    [InlineData("2", 3, "2.000")]
    [InlineData("12.9", 0, "13")]
    public void Number_DecimalsRoundHalfAwayFromZero(string input, int decimals, string expected) =>
        PrintValueFormatter.Number(input, thousands: false, uppercase: false, decimals).ShouldBe(expected);

    [Fact]
    public void Number_WithoutDecimals_KeepsDigitsAsGiven()
    {
        PrintValueFormatter.Number("12.3400", thousands: false, uppercase: false, decimals: null).ShouldBe("12.3400");
        PrintValueFormatter.Number("12345.6000", thousands: true, uppercase: false, decimals: null).ShouldBe("12,345.6000");
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12abc")]
    public void Number_Unparseable_ReturnsRawUnchanged(string input) =>
        PrintValueFormatter.Number(input, thousands: true, uppercase: false, decimals: 2).ShouldBe(input);

    [Theory]
    [InlineData("0", "零元整")]
    [InlineData("1", "壹元整")]
    [InlineData("10", "壹拾元整")]
    [InlineData("105", "壹佰零伍元整")]
    [InlineData("1000", "壹仟元整")]
    [InlineData("10001", "壹万零壹元整")]
    [InlineData("123456789", "壹亿贰仟叁佰肆拾伍万陆仟柒佰捌拾玖元整")]
    [InlineData("100000001", "壹亿零壹元整")]
    [InlineData("100000000", "壹亿元整")]
    [InlineData("1234.56", "壹仟贰佰叁拾肆元伍角陆分")]
    [InlineData("1234.5", "壹仟贰佰叁拾肆元伍角")]
    [InlineData("1234.06", "壹仟贰佰叁拾肆元零陆分")]
    [InlineData("0.5", "伍角")]
    [InlineData("0.05", "伍分")]
    [InlineData("-8", "负捌元整")]
    [InlineData("1.005", "壹元零壹分")]
    public void ChineseCapital_FollowsAmountConventions(string input, string expected) =>
        PrintValueFormatter.ChineseCapital(decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(expected);

    [Fact]
    public void ChineseCapital_BeyondRange_IsNull() => PrintValueFormatter.ChineseCapital(1e16m).ShouldBeNull();

    [Fact]
    public void Number_Uppercase_WinsOverThousands() =>
        PrintValueFormatter.Number("12.5", thousands: true, uppercase: true, decimals: null).ShouldBe("壹拾贰元伍角");

    [Theory]
    [InlineData("2026-12-31", "yyyy/MM/dd", "2026/12/31")]
    [InlineData("2026-12-31", "yyyy年MM月dd日", "2026年12月31日")]
    [InlineData("2026-12-31T08:05:09+08:00", "yyyy-MM-dd HH:mm:ss", "2026-12-31 08:05:09")]
    [InlineData("2026-12-31T08:05:09+08:00", "HH:mm", "08:05")]
    [InlineData("2026-12-31T08:05:09+08:00", "MM-dd HH:mm", "12-31 08:05")]
    public void Date_FormatsInFactoryTimeZone(string input, string form, string expected) =>
        PrintValueFormatter.Date(input, form, _shanghai).ShouldBe(expected);

    [Fact]
    public void Date_UtcInstant_IsConvertedToFactoryTimeZone() =>
        PrintValueFormatter.Date("2026-12-31T20:00:00Z", "yyyy-MM-dd HH:mm", _shanghai).ShouldBe("2027-01-01 04:00");

    [Fact]
    public void Date_DateOnlyValue_DoesNotShiftAcrossTimeZones() =>
        PrintValueFormatter.Date("2026-12-31", null, TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")).ShouldBe("2026-12-31");

    [Fact]
    public void Date_Unparseable_ReturnsRaw() => PrintValueFormatter.Date("下周一", "yyyy-MM-dd", _shanghai).ShouldBe("下周一");

    [Fact]
    public void Format_DefaultReturnsRaw() =>
        PrintValueFormatter.Format("1234", PrintFormats.Default, null, thousands: true, uppercase: false, decimals: null, _shanghai).ShouldBe("1234");
}
