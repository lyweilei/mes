using Sample.Domain.Vouchers;

namespace Sample.UnitTests;

/// <summary>样例单据领域规则（BE-408）。</summary>
public class VoucherTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_Valid_TrimsAndStartsAsDraft()
    {
        var result = Voucher.Create(" V-1 ", " 标题 ", " 备注 ", [], _now, _user);

        result.IsSuccess.ShouldBeTrue();
        var item = result.Value;
        item.Code.ShouldBe("V-1");
        item.Title.ShouldBe("标题");
        item.Remark.ShouldBe("备注");
        item.Status.ShouldBe(VoucherStatuses.Draft);
        item.IsEditable.ShouldBeTrue();
    }

    [Fact]
    public void Create_Invalid_ReportsAllErrors()
    {
        var result = Voucher.Create(" ", null, new string('a', 501), [], _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}").Order(StringComparer.Ordinal)
            .ShouldBe(["code:validation.required", "remark:validation.max_length", "title:validation.required"]);
    }

    [Fact]
    public void SetStatus_NonDraft_IsNotEditable()
    {
        var item = Voucher.Create("V-1", "A", null, [], _now, _user).Value;

        item.SetStatus(VoucherStatuses.Submitted, _now.AddMinutes(1), _user);

        item.Status.ShouldBe(VoucherStatuses.Submitted);
        item.IsEditable.ShouldBeFalse();
        item.UpdatedAt.ShouldBe(_now.AddMinutes(1));
    }

    [Fact]
    public void SetStatus_Unknown_Throws() =>
        Should.Throw<ArgumentException>(() => Voucher.Create("V-1", "A", null, [], _now, _user).Value.SetStatus("unknown", _now, _user));
}
