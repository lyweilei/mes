using System.Text.Json.Nodes;
using BaseData.Domain.Boms;

namespace BaseData.UnitTests;

/// <summary>BOM 聚合的领域规则（BE-211）：草稿才可改、行号重排、表头校验。</summary>
public class BomTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.CreateVersion7();
    private static readonly Guid _parent = Guid.CreateVersion7();

    private static Bom NewBom() => Bom.Create("BOM-1", _parent, "V1", null, null, [], null, _now, _user).Value;

    private static BomLine NewLine(decimal qty = 1) => BomLine.Create(Guid.CreateVersion7(), qty, 0, false, null, []);

    [Fact]
    public void Create_Valid_StartsAsDraft()
    {
        var bom = NewBom();

        bom.Status.ShouldBe(BomStatuses.Draft);
        bom.VersionNo.ShouldBe("V1");
        bom.ParentMaterialId.ShouldBe(_parent);
    }

    [Fact]
    public void Create_Invalid_ReportsEveryField()
    {
        var result = Bom.Create(" ", null, "", null, new string('备', 501), [], null, _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => error.Field).ShouldBe([BomFields.Code, BomFields.ParentMaterialId, BomFields.VersionNo, BomFields.Remark]);
    }

    [Theory]
    [InlineData(BomStatuses.InReview)]
    [InlineData(BomStatuses.Active)]
    [InlineData(BomStatuses.Inactive)]
    public void Update_WhenNotDraft_IsLocked(string status)
    {
        var bom = NewBom();
        bom.SetStatus(status, _now, _user);

        var result = bom.Update(_parent, "V2", null, null, [], _now, _user);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(BomErrors.VersionLocked);
        bom.VersionNo.ShouldBe("V1");
    }

    [Fact]
    public void Update_Draft_ChangesHeader()
    {
        var bom = NewBom();

        var result = bom.Update(_parent, " V2 ", new DateOnly(2027, 1, 1), "备注", new JsonObject { ["x"] = 1 }, _now.AddHours(1), _user);

        result.IsSuccess.ShouldBeTrue();
        bom.VersionNo.ShouldBe("V2");
        bom.EffectiveDate.ShouldBe(new DateOnly(2027, 1, 1));
        bom.Remark.ShouldBe("备注");
        bom.UpdatedAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    public void SetStatus_UnknownStatus_Throws() =>
        Should.Throw<ArgumentException>(() => NewBom().SetStatus("bogus", _now, _user));

    [Fact]
    public void Lines_CanOnlyBeChangedWhileDraft()
    {
        var bom = NewBom();
        var line = NewLine();
        bom.AddLine(line);
        bom.SetStatus(BomStatuses.Active, _now, _user);

        Should.Throw<InvalidOperationException>(() => bom.AddLine(NewLine()));
        Should.Throw<InvalidOperationException>(() => bom.RemoveLine(line));
    }

    [Fact]
    public void Renumber_FollowsTheGivenOrderFromOne()
    {
        var bom = NewBom();
        var (first, second, third) = (NewLine(1), NewLine(2), NewLine(3));
        bom.AddLine(first);
        bom.AddLine(second);
        bom.AddLine(third);

        bom.Renumber([third, first, second]);

        bom.Lines.Select(line => line.Qty).ShouldBe([3m, 1m, 2m]);
        bom.Lines.Select(line => line.LineNo).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void AddLine_AttachesTheLineToTheBom()
    {
        var bom = NewBom();
        var line = NewLine();

        bom.AddLine(line);

        line.BomId.ShouldBe(bom.Id);
    }

    [Theory]
    [InlineData("BOM-1", "V1", "V2", "BOM-1-V2")]
    [InlineData("BOM-1-V1", "V1", "V2", "BOM-1-V2")]
    [InlineData("BOM-1-V2", "V2", "V3", "BOM-1-V3")]
    public void VersionCode_AppendsTheVersion_AndReplacesThePreviousSuffix(string source, string sourceVersion, string version, string expected) =>
        BaseData.Application.Boms.BomService.VersionCode(source, sourceVersion, version).ShouldBe(expected);

    [Fact]
    public void VersionCode_TruncatesTheBaseToFitTheLimit()
    {
        var code = BaseData.Application.Boms.BomService.VersionCode(new string('B', 50), "V1", "V12");

        code.Length.ShouldBe(Bom.CodeMaxLength);
        code.ShouldEndWith("-V12");
    }
}
