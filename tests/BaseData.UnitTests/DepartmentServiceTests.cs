using BaseData.Application.Departments;
using BaseData.Contracts.Departments;
using BaseData.Domain.Departments;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.UnitTests;

/// <summary>部门用例中与用户有关的规则（BE-102 引入用户表前，用户目录由测试替身提供）。</summary>
public class DepartmentServiceTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private readonly IDepartmentRepository _repository = Substitute.For<IDepartmentRepository>();
    private readonly IDepartmentUserDirectory _users = Substitute.For<IDepartmentUserDirectory>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly DepartmentService _service;

    public DepartmentServiceTests()
    {
        _tenant.TenantId.Returns(Guid.CreateVersion7());
        _tenant.UserId.Returns(Guid.CreateVersion7());
        _tenant.IsResolved.Returns(true);
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result<DepartmentDto>>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<Result<DepartmentDto>>>>()(CancellationToken));
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<Result>>>()(CancellationToken));
        _service = new DepartmentService(_repository, _users, Unrestricted(), Substitute.For<IOrganizationDirectory>(), _tenant, new FakeTimeProvider());
    }

    private static IDataScopeProvider Unrestricted()
    {
        var scopes = Substitute.For<IDataScopeProvider>();
        scopes.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(DataScope.Everything);
        return scopes;
    }

    [Fact]
    public async Task Create_LeaderNotFound_ReturnsReferenceInvalid()
    {
        var leader = Guid.CreateVersion7();
        _users.FindUserAsync(leader, Arg.Any<CancellationToken>()).Returns((DepartmentUserInfo?)null);

        var result = await _service.CreateAsync(new SaveDepartmentRequest { Code = "D1", Name = "机加", LeaderUserId = leader }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.FieldErrors.Select(error => $"{error.Field}:{error.Code}").ShouldBe(["leaderUserId:validation.reference_invalid"]);
        _repository.DidNotReceive().Add(Arg.Any<Department>());
    }

    [Fact]
    public async Task Create_DisabledLeader_ReturnsRecordDisabled()
    {
        var leader = Guid.CreateVersion7();
        _users.FindUserAsync(leader, Arg.Any<CancellationToken>()).Returns(new DepartmentUserInfo("张三", IsEnabled: false));

        var result = await _service.CreateAsync(new SaveDepartmentRequest { Code = "D1", Name = "机加", LeaderUserId = leader }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(CommonErrors.RecordDisabled);
        result.Error.Args["name"].ShouldBe("张三");
    }

    [Fact]
    public async Task Create_EnabledLeader_Succeeds()
    {
        var leader = Guid.CreateVersion7();
        _users.FindUserAsync(leader, Arg.Any<CancellationToken>()).Returns(new DepartmentUserInfo("张三", IsEnabled: true));

        var result = await _service.CreateAsync(new SaveDepartmentRequest { Code = "D1", Name = "机加", LeaderUserId = leader }, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.LeaderUserId.ShouldBe(leader);
    }

    [Fact]
    public async Task Delete_WithUsers_ReturnsReferenced()
    {
        var created = Department.Create("D1", "机加", null, null, true, DateTimeOffset.UnixEpoch, Guid.CreateVersion7()).Value;
        _repository.FindAsync(created.Id, Arg.Any<CancellationToken>()).Returns(created);
        _repository.HasChildrenAsync(created.Id, Arg.Any<CancellationToken>()).Returns(false);
        _users.HasUsersAsync(created.Id, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.DeleteAsync(created.Id, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(CommonErrors.RecordReferenced);
        _repository.DidNotReceive().Remove(Arg.Any<Department>());
    }
}
