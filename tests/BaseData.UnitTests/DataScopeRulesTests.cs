using BaseData.Application;
using Platform.Kernel.Permissions;

namespace BaseData.UnitTests;

public class DataScopeRulesTests
{
    private static readonly Guid _me = Guid.CreateVersion7();
    private static readonly Guid _d1 = Guid.CreateVersion7();
    private static readonly Guid _d2 = Guid.CreateVersion7();

    private static DataScope Scope(bool all = false, bool self = false, params Guid[] departments) =>
        new(all, self, new HashSet<Guid>(departments));

    [Fact]
    public void CanSeeUser_All_SeesEveryone()
    {
        DataScopeRules.CanSeeUser(DataScope.Everything, _me, Guid.CreateVersion7(), []).ShouldBeTrue();
    }

    [Fact]
    public void CanSeeUser_Nothing_SeesNoOne_NotEvenSelf()
    {
        DataScopeRules.CanSeeUser(DataScope.Nothing, _me, _me, [_d1]).ShouldBeFalse();
    }

    [Fact]
    public void CanSeeUser_Self_OnlyOwnRecord()
    {
        var scope = Scope(self: true);

        DataScopeRules.CanSeeUser(scope, _me, _me, []).ShouldBeTrue();
        DataScopeRules.CanSeeUser(scope, _me, Guid.CreateVersion7(), [_d1]).ShouldBeFalse();
    }

    [Fact]
    public void CanSeeUser_Departments_AnyOverlapCounts_UsersWithoutDepartmentAreHidden()
    {
        var scope = Scope(departments: [_d1]);

        DataScopeRules.CanSeeUser(scope, _me, Guid.CreateVersion7(), [_d2, _d1]).ShouldBeTrue();
        DataScopeRules.CanSeeUser(scope, _me, Guid.CreateVersion7(), [_d2]).ShouldBeFalse();
        DataScopeRules.CanSeeUser(scope, _me, Guid.CreateVersion7(), []).ShouldBeFalse();
    }

    [Fact]
    public void CanSeeDepartment_VisibleDepartments_OrOwnDepartmentsForSelf()
    {
        DataScopeRules.CanSeeDepartment(Scope(departments: [_d1]), _d1, new HashSet<Guid>()).ShouldBeTrue();
        DataScopeRules.CanSeeDepartment(Scope(departments: [_d1]), _d2, new HashSet<Guid>()).ShouldBeFalse();
        DataScopeRules.CanSeeDepartment(Scope(self: true), _d2, new HashSet<Guid> { _d2 }).ShouldBeTrue();
        DataScopeRules.CanSeeDepartment(Scope(self: true), _d1, new HashSet<Guid> { _d2 }).ShouldBeFalse();
        DataScopeRules.CanSeeDepartment(DataScope.Everything, _d1, new HashSet<Guid>()).ShouldBeTrue();
    }
}
