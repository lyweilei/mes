using BaseData.Domain.Departments;

namespace BaseData.UnitTests;

public class DepartmentTreeTests
{
    private static readonly Guid _root = Guid.CreateVersion7();
    private static readonly Guid _child = Guid.CreateVersion7();
    private static readonly Guid _grandchild = Guid.CreateVersion7();
    private static readonly Guid _other = Guid.CreateVersion7();

    private static readonly Dictionary<Guid, Guid?> _tree = new()
    {
        [_root] = null,
        [_child] = _root,
        [_grandchild] = _child,
        [_other] = null,
    };

    [Fact]
    public void ParentIsSelf_IsCycle() => DepartmentTree.WouldCreateCycle(_child, _child, _tree).ShouldBeTrue();

    [Fact]
    public void ParentIsDirectChild_IsCycle() => DepartmentTree.WouldCreateCycle(_root, _child, _tree).ShouldBeTrue();

    [Fact]
    public void ParentIsDeepDescendant_IsCycle() => DepartmentTree.WouldCreateCycle(_root, _grandchild, _tree).ShouldBeTrue();

    [Fact]
    public void ParentIsAncestorOrUnrelated_IsNotCycle()
    {
        DepartmentTree.WouldCreateCycle(_grandchild, _root, _tree).ShouldBeFalse();
        DepartmentTree.WouldCreateCycle(_child, _other, _tree).ShouldBeFalse();
    }

    [Fact]
    public void NoParent_IsNotCycle() => DepartmentTree.WouldCreateCycle(_root, null, _tree).ShouldBeFalse();

    [Fact]
    public void ExistingCycleInData_IsRejectedInsteadOfLooping()
    {
        var a = Guid.CreateVersion7();
        var b = Guid.CreateVersion7();
        var broken = new Dictionary<Guid, Guid?> { [a] = b, [b] = a };

        DepartmentTree.WouldCreateCycle(_other, a, broken).ShouldBeTrue();
    }
}
