using System.Text.Json.Nodes;
using BaseData.Domain.Processes;

namespace BaseData.UnitTests;

/// <summary>工序领域规则（BE-209）。</summary>
public class ProcessTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    [Fact]
    public void Create_Valid_TrimsAndDefaultsToActive()
    {
        var result = Process.Create(" P-1 ", " 车削 ", ProcessingTypes.SelfMade, null, [], _now, _user);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Code.ShouldBe("P-1");
        result.Value.Name.ShouldBe("车削");
        result.Value.Status.ShouldBe(ProcessStatuses.Active);
        result.Value.ReportUsers.ShouldBeEmpty("没有报工权限行即所有用户可报工");
        result.Value.DefectItems.ShouldBeEmpty();
    }

    [Fact]
    public void Create_MissingOrInvalid_ReportsAllFields()
    {
        var result = Process.Create(" ", null, "other", "draft", [], _now, _user);

        result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}").Order(StringComparer.Ordinal)
            .ShouldBe(["code:validation.required", "name:validation.required", "processingType:validation.option_invalid", "status:validation.option_invalid"]);
    }

    [Fact]
    public void Create_ProcessingTypeRequired() =>
        Process.Create("P-1", "车削", null, null, [], _now, _user).Error.FieldErrors.ShouldHaveSingleItem().Field.ShouldBe("processingType");

    [Fact]
    public void Update_ChangesHeaderAndTouches()
    {
        var process = Process.Create("P-1", "车削", ProcessingTypes.SelfMade, null, [], _now, _user).Value;

        var result = process.Update("外协车削", ProcessingTypes.Outsourced, ProcessStatuses.Disabled, new JsonObject(), _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        process.Code.ShouldBe("P-1");
        process.ProcessingType.ShouldBe(ProcessingTypes.Outsourced);
        process.IsEnabled.ShouldBeFalse();
        process.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void AddAndRemoveRows_AttachToProcess()
    {
        var process = Process.Create("P-1", "车削", ProcessingTypes.SelfMade, null, [], _now, _user).Value;
        var user = ProcessReportUser.Create(Guid.CreateVersion7(), []);
        var item = ProcessDefectItem.Create(Guid.CreateVersion7(), []);

        process.AddReportUser(user);
        process.AddDefectItem(item);

        user.ProcessId.ShouldBe(process.Id);
        item.ProcessId.ShouldBe(process.Id);
        process.ReportUsers.ShouldHaveSingleItem();
        process.RemoveReportUser(user);
        process.ReportUsers.ShouldBeEmpty();
        process.DefectItems.ShouldHaveSingleItem();
    }
}
