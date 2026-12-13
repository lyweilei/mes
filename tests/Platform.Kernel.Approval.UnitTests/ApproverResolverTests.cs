using NSubstitute;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Approval.UnitTests;

public sealed class ApproverResolverTests
{
    private static readonly Guid _initiator = Guid.CreateVersion7();
    private static readonly Guid _workshop = Guid.CreateVersion7();
    private static readonly Guid _factory = Guid.CreateVersion7();
    private static readonly Guid _company = Guid.CreateVersion7();
    private static readonly Guid _workshopLeader = Guid.CreateVersion7();
    private static readonly Guid _factoryLeader = Guid.CreateVersion7();
    private static readonly Guid _companyLeader = Guid.CreateVersion7();

    [Fact]
    public async Task Superior_Level1_TakesLeaderOfInitiatorDepartment()
    {
        var resolver = Create();

        var result = await resolver.ResolveAsync(Superior(1), _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_workshopLeader]);
    }

    [Fact]
    public async Task Superior_Level2_GoesOneDepartmentUp()
    {
        var result = await Create().ResolveAsync(Superior(2), _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_factoryLeader]);
    }

    [Fact]
    public async Task Superior_WhenInitiatorIsTheLeader_SkipsToParentDepartment()
    {
        var result = await Create(workshopLeader: _initiator).ResolveAsync(Superior(1), _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_factoryLeader]);
    }

    [Fact]
    public async Task Superior_SameLeaderOfTwoLevels_CountsOnce()
    {
        var result = await Create(factoryLeader: _workshopLeader).ResolveAsync(Superior(2), _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_companyLeader]);
    }

    [Fact]
    public async Task Superior_BeyondTopDepartment_IsMissing()
    {
        var result = await Create().ResolveAsync(Superior(4), _initiator, _workshop, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.TopReached);
    }

    [Fact]
    public async Task Superior_DepartmentWithoutLeader_IsMissingWithDepartmentName()
    {
        var result = await Create(noWorkshopLeader: true).ResolveAsync(Superior(1), _initiator, _workshop, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.NoLeader);
        result.Failure.Args["department"].ShouldBe("workshop");
    }

    [Fact]
    public async Task Superior_DisabledLeader_IsMissing()
    {
        var result = await Create(disabled: [_workshopLeader]).ResolveAsync(Superior(1), _initiator, _workshop, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.LeaderDisabled);
    }

    [Fact]
    public async Task Superior_WithoutInitiatorDepartment_IsMissing()
    {
        var result = await Create().ResolveAsync(Superior(1), _initiator, null, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.InitiatorNoDepartment);
    }

    [Fact]
    public async Task Superior_CyclicDepartments_DoNotLoopForever()
    {
        var organization = Substitute.For<IOrganizationDirectory>();
        var a = Guid.CreateVersion7();
        var b = Guid.CreateVersion7();
        organization.GetDepartmentAsync(a, Arg.Any<CancellationToken>()).Returns(new DepartmentInfo(a, "a", b, _initiator));
        organization.GetDepartmentAsync(b, Arg.Any<CancellationToken>()).Returns(new DepartmentInfo(b, "b", a, _initiator));
        organization.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>().ToHashSet());

        var result = await new ApproverResolver(organization, Substitute.For<IRoleDirectory>())
            .ResolveAsync(Superior(1), _initiator, a, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.TopReached);
    }

    [Fact]
    public async Task DepartmentLeader_WithoutSpecifiedDepartment_UsesInitiatorDepartment()
    {
        var node = new ApprovalNode { Kind = ApprovalNodeKind.DepartmentLeader };

        var result = await Create().ResolveAsync(node, _initiator, _factory, CancellationToken.None);

        result.UserIds.ShouldBe([_factoryLeader]);
    }

    [Fact]
    public async Task DepartmentLeader_WithSpecifiedDepartment_IgnoresInitiatorDepartment()
    {
        var node = new ApprovalNode { Kind = ApprovalNodeKind.DepartmentLeader, DepartmentId = _company };

        var result = await Create().ResolveAsync(node, _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_companyLeader]);
    }

    [Fact]
    public async Task DepartmentLeader_MayBeTheInitiator()
    {
        var node = new ApprovalNode { Kind = ApprovalNodeKind.DepartmentLeader };

        var result = await Create(workshopLeader: _initiator).ResolveAsync(node, _initiator, _workshop, CancellationToken.None);

        result.UserIds.ShouldBe([_initiator]);
    }

    [Fact]
    public async Task User_KeepsOnlyEnabledUsers()
    {
        var a = Guid.CreateVersion7();
        var b = Guid.CreateVersion7();
        var node = new ApprovalNode { Kind = ApprovalNodeKind.User, UserIds = [a, b] };

        var result = await Create(disabled: [a]).ResolveAsync(node, _initiator, null, CancellationToken.None);

        result.UserIds.ShouldBe([b]);
    }

    [Fact]
    public async Task User_AllDisabled_IsMissing()
    {
        var a = Guid.CreateVersion7();
        var node = new ApprovalNode { Kind = ApprovalNodeKind.User, UserIds = [a] };

        var result = await Create(disabled: [a]).ResolveAsync(node, _initiator, null, CancellationToken.None);

        result.Failure!.Key.ShouldBe(SuspendReason.UsersDisabled);
    }

    [Fact]
    public async Task Role_ReturnsEnabledMembers_AndEmptyRoleIsMissing()
    {
        var member = Guid.CreateVersion7();
        var roleId = Guid.CreateVersion7();
        var emptyRole = Guid.CreateVersion7();
        var roles = Substitute.For<IRoleDirectory>();
        roles.GetRoleUserIdsAsync(roleId, Arg.Any<CancellationToken>()).Returns(new HashSet<Guid> { member });
        roles.GetRoleUserIdsAsync(emptyRole, Arg.Any<CancellationToken>()).Returns(new HashSet<Guid>());
        var resolver = Create(roles: roles);

        (await resolver.ResolveAsync(new ApprovalNode { Kind = ApprovalNodeKind.Role, RoleId = roleId }, _initiator, null, CancellationToken.None))
            .UserIds.ShouldBe([member]);
        (await resolver.ResolveAsync(new ApprovalNode { Kind = ApprovalNodeKind.Role, RoleId = emptyRole }, _initiator, null, CancellationToken.None))
            .Failure!.Key.ShouldBe(SuspendReason.RoleEmpty);
    }

    private static ApprovalNode Superior(int level) => new() { Kind = ApprovalNodeKind.Superior, Level = level };

    /// <summary>车间 → 工厂 → 公司 三级部门。</summary>
    private static ApproverResolver Create(
        Guid? workshopLeader = null, Guid? factoryLeader = null, IReadOnlyCollection<Guid>? disabled = null, IRoleDirectory? roles = null, bool noWorkshopLeader = false)
    {
        var organization = Substitute.For<IOrganizationDirectory>();
        var leaders = new Dictionary<Guid, Guid?>
        {
            [_workshop] = noWorkshopLeader ? null : workshopLeader ?? _workshopLeader,
            [_factory] = factoryLeader ?? _factoryLeader,
            [_company] = _companyLeader,
        };
        organization.GetDepartmentAsync(_workshop, Arg.Any<CancellationToken>()).Returns(new DepartmentInfo(_workshop, "workshop", _factory, leaders[_workshop]));
        organization.GetDepartmentAsync(_factory, Arg.Any<CancellationToken>()).Returns(new DepartmentInfo(_factory, "factory", _company, leaders[_factory]));
        organization.GetDepartmentAsync(_company, Arg.Any<CancellationToken>()).Returns(new DepartmentInfo(_company, "company", null, leaders[_company]));
        organization.GetEnabledUserIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>().Where(id => disabled is null || !disabled.Contains(id)).ToHashSet());
        return new ApproverResolver(organization, roles ?? Substitute.For<IRoleDirectory>());
    }
}
