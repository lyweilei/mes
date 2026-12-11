using BaseData.Domain.Units;

namespace BaseData.UnitTests;

/// <summary>计量单位领域规则（BE-113）。</summary>
public class UnitTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_Valid_Succeeds_AndRoundsByItsRule()
    {
        var unit = Unit.Create(" KG ", " 千克 ", 3, "half_up", true, _now, null).Value;

        unit.Code.ShouldBe("KG");
        unit.Name.ShouldBe("千克");
        unit.Round(1.23456m).ShouldBe(1.235m);
    }

    [Fact]
    public void Round_FollowsConfiguredRule()
    {
        Unit.Create("A", "a", 0, "up", true, _now, null).Value.Round(1.1m).ShouldBe(2m);
        Unit.Create("B", "b", 0, "down", true, _now, null).Value.Round(1.9m).ShouldBe(1m);
    }

    [Theory]
    [InlineData(-1, "validation.min")]
    [InlineData(7, "validation.max")]
    public void Create_ScaleOutOfRange_Fails(int scale, string key)
    {
        var error = Unit.Create("A", "a", scale, "half_up", true, _now, null).Error.FieldErrors.Single();

        error.Field.ShouldBe(UnitFields.Scale);
        error.MessageKey.ShouldBe(key);
    }

    [Fact]
    public void Create_MissingScale_Required() =>
        Unit.Create("A", "a", null, "half_up", true, _now, null).Error.FieldErrors.Single().MessageKey.ShouldBe("validation.required");

    [Theory]
    [InlineData(null, "validation.required")]
    [InlineData(" ", "validation.required")]
    [InlineData("round", "validation.option_invalid")]
    public void Create_BadRounding_Fails(string? rounding, string key) =>
        Unit.Create("A", "a", 2, rounding, true, _now, null).Error.FieldErrors.Single().MessageKey.ShouldBe(key);

    [Fact]
    public void Create_BlankCodeAndName_ReportsBoth() =>
        Unit.Create(" ", null, 2, "up", true, _now, null).Error.FieldErrors.Select(error => error.Field).ShouldBe([UnitFields.Code, UnitFields.Name]);

    [Fact]
    public void Update_ChangesRuleAndKeepsCode()
    {
        var unit = Unit.Create("A", "a", 0, "half_up", true, _now, null).Value;

        unit.Update("b", 2, "down", false, _now.AddHours(1), null).IsSuccess.ShouldBeTrue();

        unit.Code.ShouldBe("A");
        unit.Scale.ShouldBe(2);
        unit.IsEnabled.ShouldBeFalse();
        unit.Round(1.239m).ShouldBe(1.23m);
    }
}
