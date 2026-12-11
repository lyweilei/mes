using Platform.Kernel.Numbering;

namespace Platform.Kernel.Numbering.UnitTests;

/// <summary>编码规则的纯函数（BE-107）：校验、渲染、计数范围键。</summary>
public class NumberFormatTests
{
    private static readonly DateOnly _day = new(2026, 12, 11);
    private static readonly string[] _categories = ["category"];

    private static NumberingSegment Prefix(string text) => new() { Kind = NumberingSegmentKind.Prefix, Text = text };

    private static NumberingSegment Date(NumberingDateFormat format) => new() { Kind = NumberingSegmentKind.Date, DateFormat = format };

    private static NumberingSegment Category(string key = "category") => new() { Kind = NumberingSegmentKind.Category, CategoryKey = key };

    private static NumberingSegment Serial(int length = 4, NumberingReset reset = NumberingReset.Never, long? start = null) =>
        new() { Kind = NumberingSegmentKind.Serial, Length = length, Reset = reset, Start = start };

    private static NumberingContext WithCategory(string value) => new() { Categories = new Dictionary<string, string> { ["category"] = value } };

    [Fact]
    public void Render_PrefixDateSerial_PadsAndFormats()
    {
        var code = NumberFormat.Render([Prefix("WO-"), Date(NumberingDateFormat.YearMonthDay), Serial(4)], null, _day, 7);

        code.Value.ShouldBe("WO-202612110007");
    }

    [Theory]
    [InlineData(NumberingDateFormat.Year, "2026")]
    [InlineData(NumberingDateFormat.YearMonth, "202612")]
    [InlineData(NumberingDateFormat.YearMonthDay, "20261211")]
    public void Render_DateFormats(NumberingDateFormat format, string expected) =>
        NumberFormat.Render([Date(format), Serial(1)], null, _day, 1).Value.ShouldBe(expected + "1");

    [Fact]
    public void Render_CategorySegment_UsesTrimmedValue() =>
        NumberFormat.Render([Category(), Serial(4)], WithCategory(" A01 "), _day, 12).Value.ShouldBe("A010012");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Render_MissingCategory_Fails(string? value)
    {
        var context = value is null ? null : WithCategory(value);

        var result = NumberFormat.Render([Category(), Serial()], context, _day, 1);

        result.Error.Code.ShouldBe(NumberingErrors.CategoryRequired);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("中文")]
    [InlineData("0123456789012345678901234567890")]
    public void Render_InvalidCategoryValue_Fails(string value) =>
        NumberFormat.Render([Category(), Serial()], WithCategory(value), _day, 1).Error.Code.ShouldBe(NumberingErrors.CategoryInvalid);

    [Fact]
    public void ScopeKey_SeparatesCategories()
    {
        NumberingSegment[] segments = [Category(), Serial()];

        var a = NumberFormat.ScopeKey(segments, WithCategory("A"), _day).Value;
        var b = NumberFormat.ScopeKey(segments, WithCategory("B"), _day).Value;

        a.ShouldNotBe(b);
    }

    [Theory]
    [InlineData(NumberingReset.Never, 1, 1)]
    [InlineData(NumberingReset.Daily, 12, 11)]
    [InlineData(NumberingReset.Monthly, 12, 1)]
    [InlineData(NumberingReset.Yearly, 1, 1)]
    public void ScopeKey_ResetPeriod(NumberingReset reset, int month, int day)
    {
        NumberingSegment[] segments = [Prefix("P"), Serial(4, reset)];

        var first = NumberFormat.ScopeKey(segments, null, _day).Value;
        var sameInPeriod = NumberFormat.ScopeKey(segments, null, new DateOnly(2026, month, day)).Value;
        var nextYear = NumberFormat.ScopeKey(segments, null, new DateOnly(2027, 12, 11)).Value;

        sameInPeriod.ShouldBe(first);
        if (reset != NumberingReset.Never)
        {
            nextYear.ShouldNotBe(first);
        }
        else
        {
            nextYear.ShouldBe(first);
        }
    }

    [Fact]
    public void ScopeKey_Daily_ChangesNextDay()
    {
        NumberingSegment[] segments = [Serial(4, NumberingReset.Daily)];

        NumberFormat.ScopeKey(segments, null, _day).Value.ShouldNotBe(NumberFormat.ScopeKey(segments, null, _day.AddDays(1)).Value);
    }

    [Fact]
    public void ScopeKey_ChangedPrefix_StartsNewCounter()
    {
        NumberFormat.ScopeKey([Prefix("A"), Serial()], null, _day).Value.ShouldNotBe(NumberFormat.ScopeKey([Prefix("B"), Serial()], null, _day).Value);
    }

    [Fact]
    public void Validate_ValidRule_HasNoErrors() =>
        NumberFormat.Validate([Prefix("MAT"), Category(), Date(NumberingDateFormat.Year), Serial(5, start: 100)], _categories).ShouldBeEmpty();

    [Fact]
    public void Validate_NoSerial_Fails() =>
        NumberFormat.Validate([Prefix("MAT")], _categories).ShouldContain(error => error.Field == "segments");

    [Fact]
    public void Validate_TwoSerials_Fails() =>
        NumberFormat.Validate([Serial(), Serial()], _categories).ShouldContain(error => error.Field == "segments");

    [Fact]
    public void Validate_Empty_Fails() =>
        NumberFormat.Validate([], _categories).ShouldContain(error => error.Field == "segments");

    [Fact]
    public void Validate_TooManySegments_Fails() =>
        NumberFormat.Validate([.. Enumerable.Repeat(Prefix("A"), NumberFormat.MaxSegments), Serial()], _categories).ShouldContain(error => error.Field == "segments");

    [Fact]
    public void Validate_UnknownCategoryKey_ReportsSegmentPath() =>
        NumberFormat.Validate([Category("nope"), Serial()], _categories).ShouldContain(error => error.Field == "segments[0].categoryKey");

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("中文")]
    [InlineData("123456789012345678901")]
    public void Validate_BadPrefix_Fails(string text) =>
        NumberFormat.Validate([Prefix(text), Serial()], _categories).ShouldContain(error => error.Field == "segments[0].text");

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Validate_SerialLengthOutOfRange_Fails(int length) =>
        NumberFormat.Validate([Serial(length)], _categories).ShouldContain(error => error.Field == "segments[0].length");

    [Fact]
    public void Validate_StartBeyondLength_Fails() =>
        NumberFormat.Validate([Serial(2, start: 100)], _categories).ShouldContain(error => error.Field == "segments[0].start");

    [Fact]
    public void MaxSerial_IsAllNines()
    {
        NumberFormat.MaxSerial(1).ShouldBe(9);
        NumberFormat.MaxSerial(12).ShouldBe(999_999_999_999);
    }

    [Fact]
    public void Today_UsesBeijingTime()
    {
        // UTC 2026-12-10 20:00 已是北京时间 12-11
        NumberFormat.Today(new DateTimeOffset(2026, 12, 10, 20, 0, 0, TimeSpan.Zero)).ShouldBe(new DateOnly(2026, 12, 11));
    }
}
