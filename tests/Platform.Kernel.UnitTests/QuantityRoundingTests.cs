using Platform.Kernel.Quantities;
using Platform.Kernel.UnitTests.Schemas;

namespace Platform.Kernel.UnitTests;

/// <summary>数量的统一舍入（BE-113，方案 §5.1）。</summary>
public class QuantityRoundingTests
{
    [Theory]
    [InlineData("2.5", 0, "3")]
    [InlineData("2.4", 0, "2")]
    [InlineData("-2.5", 0, "-3")]
    [InlineData("1.005", 2, "1.01")]
    [InlineData("1.004", 2, "1")]
    [InlineData("0.1234565", 6, "0.123457")]
    [InlineData("12", 3, "12")]
    public void HalfUp_RoundsMidpointAwayFromZero(string value, int scale, string expected) =>
        QuantityRounding.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), scale, RoundingRule.HalfUp)
            .ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("2.0001", 0, "3")]
    [InlineData("2", 0, "2")]
    [InlineData("2.000", 0, "2")]
    [InlineData("1.231", 2, "1.24")]
    [InlineData("1.23", 2, "1.23")]
    [InlineData("0.0000001", 6, "0.000001")]
    [InlineData("-1.231", 2, "-1.24")]
    public void Up_CarriesWhenAnyRemainder(string value, int scale, string expected) =>
        QuantityRounding.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), scale, RoundingRule.Up)
            .ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("2.999", 0, "2")]
    [InlineData("1.239", 2, "1.23")]
    [InlineData("0.0000009", 6, "0")]
    [InlineData("-1.239", 2, "-1.23")]
    public void Down_Truncates(string value, int scale, string expected) =>
        QuantityRounding.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), scale, RoundingRule.Down)
            .ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void Round_InvalidScale_Throws(int scale) =>
        Should.Throw<ArgumentOutOfRangeException>(() => QuantityRounding.Round(1m, scale, RoundingRule.HalfUp));

    [Fact]
    public void Round_String_ParsesAndFormatsWithoutTrailingZeros()
    {
        QuantityRounding.Round("1.2350", 2, RoundingRule.HalfUp).ShouldBe("1.24");
        QuantityRounding.Round("3.000", 2, RoundingRule.Down).ShouldBe("3");
        QuantityRounding.Round("abc", 2, RoundingRule.Down).ShouldBeNull();
        QuantityRounding.Round(null, 2, RoundingRule.Down).ShouldBeNull();
    }

    [Theory]
    [InlineData("half_up", RoundingRule.HalfUp)]
    [InlineData("up", RoundingRule.Up)]
    [InlineData("down", RoundingRule.Down)]
    public void Wire_RoundTrips(string wire, RoundingRule rule)
    {
        QuantityRounding.FromWire(wire).ShouldBe(rule);
        QuantityRounding.ToWire(rule).ShouldBe(wire);
    }

    [Fact]
    public void FromWire_Unknown_ReturnsNull() => QuantityRounding.FromWire("round").ShouldBeNull();

    /// <summary>
    /// 契约 §3.5、ADR 0057 #9：前端 <c>roundQuantity</c> 即时舍入，服务端以本实现为准，两端逐条通过同一份
    /// <c>docs/contracts/samples/rounding-cases.json</c>，保证页面上看到的结果就是落库的结果。
    /// </summary>
    [Fact]
    public void SharedRoundingCases_AllPass()
    {
        var cases = ContractSamples.ReadNode("rounding-cases.json")["cases"]!.AsArray();
        cases.Count.ShouldBeGreaterThan(0);

        var failures = new List<string>();
        foreach (var item in cases)
        {
            var value = (string)item!["value"]!;
            var scale = (int)item["scale"]!;
            var rule = (string)item["rule"]!;
            var expected = (string)item["expected"]!;
            var actual = QuantityRounding.Round(value, scale, QuantityRounding.FromWire(rule)!.Value);
            if (actual != expected)
            {
                failures.Add($"{value} / {scale} / {rule}: expected {expected}, got {actual}");
            }
        }

        failures.ShouldBeEmpty();
    }
}
