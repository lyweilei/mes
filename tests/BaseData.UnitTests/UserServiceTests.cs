using BaseData.Application.Users;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Platform.Kernel.Accounts;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace BaseData.UnitTests;

/// <summary>用户用例与平台层登录账号的同步（登记、补偿）。数据库行为见 BaseData.IntegrationTests。</summary>
public class UserServiceTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private readonly IUserRepository _repository = Substitute.For<IUserRepository>();
    private readonly ITenantUserAccountRegistry _accounts = Substitute.For<ITenantUserAccountRegistry>();
    private readonly IAccountPhoneChanger _phoneChanger = Substitute.For<IAccountPhoneChanger>();
    private readonly ITenantEntitlements _entitlements = Substitute.For<ITenantEntitlements>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly UserService _service;

    public UserServiceTests()
    {
        _tenant.TenantId.Returns(Guid.CreateVersion7());
        _tenant.UserId.Returns(Guid.CreateVersion7());
        _tenant.IsResolved.Returns(true);
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result<UserDto>>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<Result<UserDto>>>>()(CancellationToken));
        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<int>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<int>>>()(CancellationToken));
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<AppUser?>>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Func<CancellationToken, Task<AppUser?>>>()(CancellationToken));
        var scopes = Substitute.For<IDataScopeProvider>();
        scopes.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(DataScope.Everything);
        _service = new UserService(_repository, _accounts, _phoneChanger, _entitlements, scopes, _tenant, new FakeTimeProvider());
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

    private AppUser ExistingUser(string phone = "13800138000")
    {
        var user = AppUser.Create("u1", "张三", phone, [], true, DateTimeOffset.UnixEpoch, Guid.CreateVersion7()).Value;
        _repository.FindAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        return user;
    }

    [Fact]
    public async Task ChangePhone_Success_UpdatesUserAndAccount()
    {
        var user = ExistingUser();
        _phoneChanger.ChangeAsync(Arg.Any<Guid>(), user.Id, "13900139000", "123456", Arg.Any<CancellationToken>()).Returns(Result.Ok());

        var result = await _service.ChangePhoneAsync(user.Id, new ChangePhoneRequest { NewPhone = " 13900139000 ", Code = " 123456 ", Version = 1 }, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Phone.ShouldBe("13900139000");
        user.Phone.ShouldBe("13900139000");
        _repository.Received(1).ExpectVersion(user, 1);
        await _phoneChanger.DidNotReceive().RevertAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePhone_AccountSideFails_ReturnsItsErrorWithoutRevert()
    {
        var user = ExistingUser();
        _phoneChanger.ChangeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail(AuthErrors.SmsCodeInvalid));

        var result = await _service.ChangePhoneAsync(user.Id, new ChangePhoneRequest { NewPhone = "13900139000", Code = "000000", Version = 1 }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(AuthErrors.SmsCodeInvalid);
        await _phoneChanger.DidNotReceive().RevertAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePhone_SamePhone_IsRejectedBeforeTouchingAccount()
    {
        var user = ExistingUser();

        var result = await _service.ChangePhoneAsync(user.Id, new ChangePhoneRequest { NewPhone = "13800138000", Code = "123456", Version = 1 }, CancellationToken);

        result.Error.Code.ShouldBe(UserErrors.PhoneUnchanged);
        await _phoneChanger.DidNotReceive().ChangeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, "123456", "version")]
    [InlineData("13900139000", "", "code")]
    [InlineData("12345", "123456", "newPhone")]
    public async Task ChangePhone_InvalidInput_ReturnsFieldError(string? newPhone, string code, string field)
    {
        var user = ExistingUser();

        var result = await _service.ChangePhoneAsync(
            user.Id, new ChangePhoneRequest { NewPhone = newPhone ?? "13900139000", Code = code, Version = field == "version" ? null : 1 }, CancellationToken);

        result.Error.FieldErrors.ShouldContain(error => error.Field == field);
    }

    [Fact]
    public async Task ChangePhone_UnknownUser_IsNotFound()
    {
        var result = await _service.ChangePhoneAsync(Guid.CreateVersion7(), new ChangePhoneRequest { NewPhone = "13900139000", Code = "123456", Version = 1 }, CancellationToken);

        result.Error.Code.ShouldBe(CommonErrors.NotFound);
    }

    [Fact]
    public async Task ChangePhone_FailureAfterAccountChanged_RevertsAccountAndRethrows()
    {
        var user = ExistingUser();
        _phoneChanger.ChangeAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _repository.ExecuteInTransactionAsync(Arg.Any<Func<CancellationToken, Task<Result<UserDto>>>>(), Arg.Any<CancellationToken>())
            .Returns(call => RunThenFailAsync(call.Arg<Func<CancellationToken, Task<Result<UserDto>>>>()));

        await Should.ThrowAsync<InvalidOperationException>(() =>
            _service.ChangePhoneAsync(user.Id, new ChangePhoneRequest { NewPhone = "13900139000", Code = "123456", Version = 1 }, CancellationToken));

        await _phoneChanger.Received(1).RevertAsync(user.Id, "13800138000", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendPhoneChangeCode_ChecksNewPhoneThenDelegates()
    {
        var user = ExistingUser();
        _phoneChanger.SendCodeAsync(Arg.Any<Guid>(), "13900139000", "1.2.3.4", "dev", Arg.Any<CancellationToken>()).Returns(new PhoneCodeSent(60, 300));

        (await _service.SendPhoneChangeCodeAsync(user.Id, new SendPhoneChangeCodeRequest { NewPhone = "bad" }, null, null, CancellationToken)).IsFailure.ShouldBeTrue();
        (await _service.SendPhoneChangeCodeAsync(user.Id, new SendPhoneChangeCodeRequest { NewPhone = "13800138000" }, null, null, CancellationToken)).Error.Code.ShouldBe(UserErrors.PhoneUnchanged);
        var sent = await _service.SendPhoneChangeCodeAsync(user.Id, new SendPhoneChangeCodeRequest { NewPhone = "13900139000" }, "1.2.3.4", "dev", CancellationToken);

        sent.Value.ShouldBe(new PhoneCodeSent(60, 300));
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

    [Fact]
    public async Task Create_EnabledUserAtLimit_IsRejectedWithUsedAndLimit()
    {
        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(3);
        _repository.CountEnabledAsync(Arg.Any<CancellationToken>()).Returns(3);

        var result = await _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000" }, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(UserErrors.LimitReached);
        result.Error.Args["used"].ShouldBe(3);
        result.Error.Args["limit"].ShouldBe(3);
        _repository.DidNotReceive().Add(Arg.Any<AppUser>());
        await _accounts.DidNotReceive().RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_DisabledUserAtLimit_IsAllowed_BecauseItTakesNoSeat()
    {
        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(1);
        _repository.CountEnabledAsync(Arg.Any<CancellationToken>()).Returns(1);
        _accounts.RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _accounts.SetEnabledAsync(Arg.Any<Guid>(), false, Arg.Any<CancellationToken>()).Returns(Result.Ok());

        var result = await _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000", IsEnabled = false }, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Create_BelowLimit_TakesLockThenSucceeds()
    {
        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(3);
        _repository.CountEnabledAsync(Arg.Any<CancellationToken>()).Returns(2);
        _accounts.RegisterAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());

        var result = await _service.CreateAsync(new SaveUserRequest { Account = "u1", Name = "张三", Phone = "13800138000" }, CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        await _repository.Received(1).LockQuotaAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Quota_ReportsUsedLimitAndCanAdd()
    {
        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(5);
        _repository.CountEnabledAsync(Arg.Any<CancellationToken>()).Returns(7);

        var over = (await _service.GetQuotaAsync(CancellationToken)).Value;

        over.Used.ShouldBe(7);
        over.Limit.ShouldBe(5);
        over.CanAdd.ShouldBeFalse("购买数被调低到已用之下：只能等降到购买数以下");

        _entitlements.GetUserLimitAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        var unlimited = (await _service.GetQuotaAsync(CancellationToken)).Value;
        unlimited.Limit.ShouldBeNull();
        unlimited.CanAdd.ShouldBeTrue();
    }
}
