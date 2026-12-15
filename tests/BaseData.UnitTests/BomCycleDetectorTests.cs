using BaseData.Domain.Boms;

namespace BaseData.UnitTests;

public class BomCycleDetectorTests
{
    private static readonly Guid _a = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid _b = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid _c = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid _d = Guid.Parse("00000000-0000-0000-0000-00000000000d");

    private static Dictionary<Guid, IReadOnlyList<Guid>> Graph(params (Guid Parent, Guid[] Children)[] edges) =>
        edges.ToDictionary(edge => edge.Parent, edge => (IReadOnlyList<Guid>)edge.Children);

    [Fact]
    public void NoActiveStructure_HasNoCycle() =>
        BomCycleDetector.FindCycle(_a, [_b, _c], Graph()).ShouldBeNull();

    [Fact]
    public void ParentUsedAsItsOwnChild_ReturnsSelfLoop() =>
        BomCycleDetector.FindCycle(_a, [_b, _a], Graph()).ShouldBe([_a, _a]);

    [Fact]
    public void ChildReachingParentThroughActiveBoms_ReturnsTheFullPath() =>
        BomCycleDetector.FindCycle(_a, [_b], Graph((_b, [_c]), (_c, [_d, _a]))).ShouldBe([_a, _b, _c, _a]);

    [Fact]
    public void SharedChildOnDifferentBranches_IsNotACycle() =>
        BomCycleDetector.FindCycle(_a, [_b, _c], Graph((_b, [_d]), (_c, [_d]))).ShouldBeNull();

    [Fact]
    public void ExistingCycleNotInvolvingTheParent_DoesNotLoopForever() =>
        BomCycleDetector.FindCycle(_a, [_b], Graph((_b, [_c]), (_c, [_b]))).ShouldBeNull();

    [Fact]
    public void WithSeveralCycles_ReturnsTheFirstByLineOrder() =>
        BomCycleDetector.FindCycle(_a, [_c, _b], Graph((_b, [_a]), (_c, [_a]))).ShouldBe([_a, _c, _a]);
}
