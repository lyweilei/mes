using BaseData.Domain.Equipments;

namespace BaseData.UnitTests;

/// <summary>设备领域规则（BE-305）。</summary>
public class EquipmentTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_Valid_TrimsAndDefaultsToInUse()
    {
        var typeId = Guid.CreateVersion7();

        var result = Equipment.Create(" E-1 ", " 数控车床 ", " CK6140 ", typeId, "2026-03-05", " 某供应商 ", null, [], _now, _user);

        result.IsSuccess.ShouldBeTrue();
        var item = result.Value;
        item.Code.ShouldBe("E-1");
        item.Name.ShouldBe("数控车床");
        item.Model.ShouldBe("CK6140");
        item.TypeId.ShouldBe(typeId);
        item.PurchaseDate.ShouldBe(new DateOnly(2026, 3, 5));
        item.Supplier.ShouldBe("某供应商");
        item.Status.ShouldBe(EquipmentStatuses.InUse);
    }

    [Fact]
    public void Create_OptionalFieldsBlank_StoredAsNull()
    {
        var item = Equipment.Create("E-1", "A", " ", null, "", null, null, [], _now, _user).Value;

        item.Model.ShouldBeNull();
        item.TypeId.ShouldBeNull();
        item.PurchaseDate.ShouldBeNull();
        item.Supplier.ShouldBeNull();
    }

    [Fact]
    public void Create_Invalid_ReportsAllErrors()
    {
        var result = Equipment.Create(" ", null, new string('a', 101), null, "2026/03/05", new string('b', 101), "unknown", [], _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}").Order(StringComparer.Ordinal)
            .ShouldBe(
            [
                "code:validation.required",
                "model:validation.max_length",
                "name:validation.required",
                "purchaseDate:validation.date",
                "status:validation.option_invalid",
                "supplier:validation.max_length",
            ]);
    }

    [Fact]
    public void Update_ChangesFields_KeepsCode()
    {
        var item = Equipment.Create("E-1", "A", null, null, null, null, null, [], _now, _user).Value;
        var typeId = Guid.CreateVersion7();

        var result = item.Update("B", "M1", typeId, "2026-01-02", "S", EquipmentStatuses.Repairing, [], _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        item.Code.ShouldBe("E-1");
        item.Name.ShouldBe("B");
        item.TypeId.ShouldBe(typeId);
        item.PurchaseDate.ShouldBe(new DateOnly(2026, 1, 2));
        item.Status.ShouldBe(EquipmentStatuses.Repairing);
        item.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void Update_InvalidStatus_IsRejectedAndKeepsState()
    {
        var item = Equipment.Create("E-1", "A", null, null, null, null, null, [], _now, _user).Value;

        item.Update("B", null, null, null, null, "draft", [], _now, _user).IsFailure.ShouldBeTrue();

        item.Name.ShouldBe("A");
    }
}
