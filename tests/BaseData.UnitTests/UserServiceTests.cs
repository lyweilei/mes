using BaseData.Application.Users;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Platform.Kernel.Accounts;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;

namespace BaseData.UnitTests;

/// <summary>用户用例与平台层登录账号的同步（登记、补偿）。数据库行为见 BaseData.IntegrationTests。</summary>
public class UserServiceTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private readonly IUserRepository _repository = Substitute.For<IUserRepository>();
    private readonly ITenantUserAccountRegistry _accounts = Substitute.For<ITenantUserAccountRegistry>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly UserService _service;

    public UserServiceTests()
    {
        _tenant.TenantId.Returns(Guid.CreateVersion7());
        _tenant.UserId.Returns(Guid.CreateVersion7());
        _tenant.IsResolved.Returns(true);
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result<UserDto>>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<Result<UserDto>>>>()(CancellationToken));
        _service = new UserService(_repository, _accounts, _tenant, new FakeTimeProvider());
    }

    [Fact]
    public async Task Create_PhoneOccupied_ReturnsErrorWithoutKeepingAccount()
    {
        _accounts.RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), "13800138000", Arg.Any<CancellationToken>()).Returns(Result.Fail(AuthErrors.PhoneOccupied));

        var result = await _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000" }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(AuthErrors.PhoneOccupied);
        await _accounts.DidNotReceive().UnregisterAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_StatusSyncFails_UnregistersAccount()
    {
        _accounts.RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _accounts.SetEnabledAsync(Arg.Any<Guid>(), false, Arg.Any<CancellationToken>()).Returns(Result.Fail(AppError.NotFound()));

        var result = await _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000", IsEnabled = false }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        await _accounts.Received(1).UnregisterAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_FailureAfterRegistration_UnregistersAccountAndRethrows()
    {
        _accounts.RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result<UserDto>>>>(), Arg.Any<CancellationToken>())
            .Returns(call => RunThenFailAsync(call.Arg<Func<CancellationToken, Task<Result<UserDto>>>>()));

        await Should.ThrowAsync<InvalidOperationException>(() =>
            _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000" }, CancellationToken));

        await _accounts.Received(1).UnregisterAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private static async Task<Result<UserDto>> RunThenFailAsync(Func<CancellationToken, Task<Result<UserDto>>> action)
    {
        await action(CancellationToken); // 登记已发生
        throw new InvalidOperationException("提交失败");
    }

    [Fact]
    public void User_Create_NormalizesAndDeduplicatesDepartments()
    {
        var department = Guid.CreateVersion7();

        var user = AppUser.Create(" u1 ", " 张三 ", " 13800138000 ", [department, department], true, DateTimeOffset.UnixEpoch, Guid.CreateVersion7()).Value;

        user.Account.ShouldBe("u1");
        user.Phone.ShouldBe("13800138000");
        user.DepartmentIds.ShouldBe([department]);
    }
}
