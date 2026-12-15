using System.Text.Json.Nodes;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;

namespace BaseData.UnitTests;

/// <summary>工艺路线聚合的领域规则（BE-210）：草稿才可改、顺序号重排、表头校验、状态与适用物料「生效」标记同步、版本链。</summary>
public class RoutingTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();

    private static Routing NewRouting() => Routing.Create("RT-1", "主路线", "V1", null, null, [], null, null, _now, _user).Value;

    private static RoutingStep NewStep() => RoutingStep.Create(Guid.CreateVersion7(), 0, 1, 1, 1, ProcessingTypes.SelfMade, null, []);

    [Fact]
    public void Create_Valid_StartsAsDraftWithItsOwnLineage()
    {
        var routing = NewRouting();

        routing.Status.ShouldBe(RoutingStatuses.Draft);
        routing.LineageId.ShouldBe(routing.Id);
        routing.VersionNo.ShouldBe("V1");
    }

    [Fact]
    public void Create_AsNewVersion_KeepsTheLineageOfTheSource()
    {
        var source = NewRouting();

        var next = Routing.Create("RT-2", "主路线", "V2", null, null, [], source.Id, source.LineageId, _now, _user).Value;

        next.LineageId.ShouldBe(source.LineageId);
        next.SourceRoutingId.ShouldBe(source.Id);
        next.Id.ShouldNotBe(source.Id);
    }

    [Fact]
    public void Create_Invalid_ReportsEveryField()
    {
        var result = Routing.Create(" ", "", "", null, new string('备', 501), [], null, null, _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => error.Field).ShouldBe([RoutingFields.Code, RoutingFields.Name, RoutingFields.VersionNo, RoutingFields.Remark]);
    }

    [Theory]
    [InlineData(RoutingStatuses.InReview)]
    [InlineData(RoutingStatuses.Active)]
    [InlineData(RoutingStatuses.Inactive)]
    public void Update_WhenNotDraft_IsLocked(string status)
    {
        var routing = NewRouting();
        routing.SetStatus(status, _now, _user);

        var result = routing.Update("改名", "V2", null, null, [], _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(RoutingErrors.VersionLocked);
        routing.Name.ShouldBe("主路线");
    }

    [Fact]
    public void Update_Draft_ChangesHeader()
    {
        var routing = NewRouting();

        var result = routing.Update(" 新名 ", " V2 ", new DateOnly(2027, 1, 1), "备注", new JsonObject { ["x"] = 1 }, _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        routing.Name.ShouldBe("新名");
        routing.VersionNo.ShouldBe("V2");
        routing.EffectiveDate.ShouldBe(new DateOnly(2027, 1, 1));
        routing.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void SetStatus_SynchronizesTheActiveFlagOfTheMaterials()
    {
        var routing = NewRouting();
        var material = RoutingMaterial.Create(Guid.CreateVersion7(), []);
        routing.AddMaterial(material);
        material.IsActive.ShouldBeFalse();

        routing.SetStatus(RoutingStatuses.InReview, _now, _user);
        material.IsActive.ShouldBeFalse();
        routing.SetStatus(RoutingStatuses.Active, _now, _user);
        material.IsActive.ShouldBeTrue();
        routing.SetStatus(RoutingStatuses.Inactive, _now, _user);
        material.IsActive.ShouldBeFalse();
    }

    [Fact]
    public void SetStatus_UnknownStatus_Throws() =>
        Should.Throw<ArgumentException>(() => NewRouting().SetStatus("archived", _now, _user));

    [Fact]
    public void AddStep_WhenNotDraft_Throws()
    {
        var routing = NewRouting();
        routing.SetStatus(RoutingStatuses.Active, _now, _user);

        Should.Throw<InvalidOperationException>(() => routing.AddStep(NewStep()));
        Should.Throw<InvalidOperationException>(() => routing.AddMaterial(RoutingMaterial.Create(Guid.CreateVersion7(), [])));
    }

    [Fact]
    public void RenumberSteps_FollowsTheGivenOrder_AndAttachesTheRows()
    {
        var routing = NewRouting();
        var (first, second, third) = (NewStep(), NewStep(), NewStep());
        routing.AddStep(first);
        routing.AddStep(second);
        routing.AddStep(third);

        routing.RenumberSteps([third, first, second]);

        routing.Steps.Select(step => step.Id).ShouldBe([third.Id, first.Id, second.Id]);
        routing.Steps.Select(step => step.SeqNo).ShouldBe([1, 2, 3]);
        routing.Steps.ShouldAllBe(step => step.RoutingId == routing.Id);
    }

    [Fact]
    public void RemoveStep_DropsTheRow()
    {
        var routing = NewRouting();
        var step = NewStep();
        routing.AddStep(step);

        routing.RemoveStep(step);

        routing.Steps.ShouldBeEmpty();
    }
}
