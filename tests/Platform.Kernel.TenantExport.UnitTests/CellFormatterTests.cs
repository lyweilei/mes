using System.Globalization;

namespace Platform.Kernel.TenantExport.UnitTests;

public sealed class CellFormatterTests
{
    private static readonly byte[] _bytes = [1, 2, 3];
    private static readonly string[] _items = ["a", "b"];

    [Fact]
    public void Format_NullAndDbNull_AreEmpty()
    {
        CellFormatter.Format(null).ShouldBeEmpty();
        CellFormatter.Format(DBNull.Value).ShouldBeEmpty();
    }

    [Fact]
    public void Format_Decimal_KeepsDigitsWithoutRounding()
    {
        CellFormatter.Format(12345678901.123456m).ShouldBe("12345678901.123456");
        CellFormatter.Format(1.500000m).ShouldBe("1.500000");
    }

    [Fact]
    public void Format_IsCultureInvariant()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            CellFormatter.Format(1.5m).ShouldBe("1.5");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Format_DateTimeOffset_IsIso8601()
    {
        CellFormatter.Format(new DateTimeOffset(2026, 12, 18, 8, 30, 0, TimeSpan.FromHours(8))).ShouldBe("2026-12-18T08:30:00.0000000+08:00");
    }

    [Fact]
    public void Format_BoolGuidAndArray()
    {
        CellFormatter.Format(true).ShouldBe("true");
        var id = Guid.CreateVersion7();
        CellFormatter.Format(id).ShouldBe(id.ToString("D"));
        CellFormatter.Format(_items).ShouldBe("[\"a\",\"b\"]");
        CellFormatter.Format(_bytes).ShouldBe("AQID");
    }
}
