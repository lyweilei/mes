using System.Text.Json.Nodes;
using BaseData.Domain.EquipmentTypes;

namespace BaseData.UnitTests;

/// <summary>设备类型领域规则（BE-305）。</summary>
public class EquipmentTypeTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_Valid_TrimsAndDefaultsToActive()
    {
        var result = EquipmentType.Create(" ET-1 ", " 尺寸超差 ", null, [], _now, _user);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Code.ShouldBe("ET-1");
        result.Value.Name.ShouldBe("尺寸超差");
        result.Value.Status.ShouldBe(EquipmentTypeStatuses.Active);
        result.Value.IsEnabled.ShouldBeTrue();
    }

    [Fact]
    public void Create_MissingFields_ReportsAllRequired()
    {
        var result = EquipmentType.Create(" ", null, "unknown", [], _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}").Order(StringComparer.Ordinal)
            .ShouldBe(["code:validation.required", "name:validation.required", "status:validation.option_invalid"]);
    }

    [Fact]
    public void Create_TooLong_CountsCodePoints()
    {
        EquipmentType.Create(string.Concat(Enumerable.Repeat("𠀀", 50)), new string('名', 100), null, [], _now, _user).IsSuccess.ShouldBeTrue();
        EquipmentType.Create(new string('a', 51), new string('名', 101), null, [], _now, _user).Error.FieldErrors.Count.ShouldBe(2);
    }

    [Fact]
    public void Update_ChangesNameAndStatus_KeepsCode()
    {
        var item = EquipmentType.Create("ET-1", "A", null, [], _now, _user).Value;

        var result = item.Update("B", EquipmentTypeStatuses.Disabled, new JsonObject(), _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        item.Code.ShouldBe("ET-1");
        item.Name.ShouldBe("B");
        item.IsEnabled.ShouldBeFalse();
        item.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void Update_InvalidStatus_IsRejectedAndKeepsState()
    {
        var item = EquipmentType.Create("ET-1", "A", null, [], _now, _user).Value;

        item.Update("B", "draft", [], _now, _user).IsFailure.ShouldBeTrue();

        item.Name.ShouldBe("A");
    }
}
