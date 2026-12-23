using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.MultiTenancy;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>租户开通（BE-402，PRD F-O01）：新建、必选模块、管理员账号、额度、失败重试不重复、权限边界、操作日志。</summary>
public sealed class TenantProvisioningTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_900_000_000;

    private static string NextPhone() => $"1{Interlocked.Increment(ref _phoneSeed):D10}";

    private static CreateTenantRequest NewRequest(string? phone = null, string[]? modules = null, string? package = null) =>
        new("测试工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "测试工厂", null, null, null, "张三", "021-12345678", phone ?? NextPhone(), modules ?? [], 20, package, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));

    private async Task<(HttpResponseMessage Response, TenantDto? Tenant)> CreateAsync(CreateTenantRequest request)
    {
        using var client = fixture.CreateOperatorClient();
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, TestContext.Current.CancellationToken);
        var tenant = response.StatusCode == HttpStatusCode.Created
            ? await response.Content.ReadFromJsonAsync<TenantDto>(_json, TestContext.Current.CancellationToken)
            : null;
        return (response, tenant);
    }

    [Fact]
    public async Task Create_ProvisionsTenant_WithAdminAccountAndRequiredModule()
    {
        var phone = NextPhone();

        var (response, tenant) = await CreateAsync(NewRequest(phone));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        tenant.ShouldNotBeNull();
        tenant.ProvisionStatus.ShouldBe(ProvisionStatuses.Succeeded);
        tenant.ProvisionedAt.ShouldNotBeNull();
        tenant.Modules.ShouldContain("basedata");
        tenant.Steps.ShouldAllBe(step => step.Status == StepStatuses.Succeeded);
        tenant.UserLimit.ShouldBe(20);

        // 管理员登录账号已登记在这个租户下，手机号全平台唯一
        var accountTenant = await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<Guid>($"SELECT tenant_id AS \"Value\" FROM platform.tenant_user_account WHERE phone = {phone}")
            .SingleAsync(TestContext.Current.CancellationToken));
        accountTenant.ShouldBe(tenant.Id);
    }

    [Fact]
    public async Task Create_WithNonUtcValidity_NormalizesToUtc()
    {
        var request = NewRequest() with { ValidUntil = new DateTimeOffset(2099, 12, 17, 0, 0, 0, TimeSpan.FromHours(8)) };

        var (response, tenant) = await CreateAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        tenant!.ValidUntil.ShouldBe(new DateTimeOffset(2099, 12, 16, 16, 0, 0, TimeSpan.Zero));
        tenant.ValidUntil.Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task Create_RecordsPurchasedUserLimit_AsTenantEntitlement()
    {
        var (_, tenant) = await CreateAsync(NewRequest());

        await using var scope = fixture.Services.CreateAsyncScope();
        var entitlements = new TenantEntitlements(
            scope.ServiceProvider.GetRequiredService<Platform.Kernel.Data.SystemDbContext>(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Tenancy:UserLimit"] = "3" }).Build());

        (await entitlements.GetUserLimitAsync(tenant!.Id, TestContext.Current.CancellationToken)).ShouldBe(20);

        // 没有租户记录的租户仍按配置
        (await entitlements.GetUserLimitAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken)).ShouldBe(3);
    }

    [Fact]
    public async Task Create_WithInvalidInput_Returns400AndCreatesNothing()
    {
        var invalid = new CreateTenantRequest(" ", " ", " ", "no-such-key", null, "bad", null, null, "123", ["no_such_module"], 0, null, "weird", null, TimeProvider.System.GetUtcNow().AddDays(-1));

        var (response, _) = await CreateAsync(invalid);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        foreach (var field in new[] { "name", "factoryCode", "factoryName", "businessLicenseKey", "creditCode", "adminPhone", "modules", "userLimit", "kind", "validUntil" })
        {
            body.ShouldContain(field);
        }
    }

    [Fact]
    public async Task Create_WithSameAdminPhoneInAnotherTenant_Succeeds()
    {
        var phone = NextPhone();
        (await CreateAsync(NewRequest(phone))).Response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var (response, tenant) = await CreateAsync(NewRequest(phone));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        tenant.ShouldNotBeNull().ProvisionStatus.ShouldBe("succeeded");
        var count = await fixture.WithSystemAsync(db => db.Set<Tenant>().CountAsync(item => item.AdminPhone == phone, TestContext.Current.CancellationToken));
        count.ShouldBe(2);
    }

    [Fact]
    public async Task Create_WithDuplicatedFactoryCode_Returns422_CaseInsensitive()
    {
        var request = NewRequest();
        (await CreateAsync(request)).Response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var (response, _) = await CreateAsync(NewRequest() with { FactoryCode = request.FactoryCode!.ToLowerInvariant() });

        response.StatusCode.ShouldBe((HttpStatusCode)422);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("ops.tenant.factory_code_duplicated");
    }

    [Fact]
    public async Task Create_WithUnavailableConfigPackage_Returns422()
    {
        var (response, _) = await CreateAsync(NewRequest(package: "no-such-package"));

        response.StatusCode.ShouldBe((HttpStatusCode)422);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("ops.tenant.config_package_unavailable");
    }

    [Fact]
    public async Task Retry_AfterFailedStep_RunsOnlyUnfinishedSteps_AndCreatesNoDuplicates()
    {
        var phone = NextPhone();
        fixture.Packages.FailNext(1);

        var (response, failed) = await CreateAsync(NewRequest(phone, package: FakeConfigPackageApplier.KnownPackage));

        // 失败时租户保留，状态「开通失败」，已完成的步骤保持成功
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        failed!.ProvisionStatus.ShouldBe(ProvisionStatuses.Failed);
        failed.ProvisionError.ShouldNotBeNullOrEmpty();
        failed.Steps.Single(step => step.Key == "module:basedata").Status.ShouldBe(StepStatuses.Succeeded);
        failed.Steps.Single(step => step.Key == "config_package").Status.ShouldBe(StepStatuses.Failed);

        using var client = fixture.CreateOperatorClient();
        var retried = await client.PostAsync($"/ops-api/tenants/{failed.Id}/provision", content: null, TestContext.Current.CancellationToken);

        retried.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tenant = await retried.Content.ReadFromJsonAsync<TenantDto>(_json, TestContext.Current.CancellationToken);
        tenant!.ProvisionStatus.ShouldBe(ProvisionStatuses.Succeeded);
        tenant.ProvisionError.ShouldBeNull();
        tenant.Steps.ShouldAllBe(step => step.Status == StepStatuses.Succeeded);

        // 管理员只有一个账号
        var accounts = await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenant.Id}")
            .SingleAsync(TestContext.Current.CancellationToken));
        accounts.ShouldBe(1);

        // 再次重试已完成的租户：幂等，不再执行任何步骤
        var applied = fixture.Packages.ApplyCount;
        var again = await client.PostAsync($"/ops-api/tenants/{failed.Id}/provision", content: null, TestContext.Current.CancellationToken);
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        fixture.Packages.ApplyCount.ShouldBe(applied);
    }

    [Fact]
    public async Task Retry_WhileProvisioningInProgress_Returns409_UntilHeartbeatGoesStale()
    {
        var (_, created) = await CreateAsync(NewRequest(package: FakeConfigPackageApplier.KnownPackage));
        created!.ProvisionStatus.ShouldBe(ProvisionStatuses.Succeeded);

        // 模拟另一个请求正在开通：状态为开通中且心跳新鲜
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(tenant => tenant.Id == created.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(tenant => tenant.ProvisionStatus, ProvisionStatuses.Running).SetProperty(tenant => tenant.UpdatedAt, TimeProvider.System.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var client = fixture.CreateOperatorClient();
        var busy = await client.PostAsync($"/ops-api/tenants/{created.Id}/provision", content: null, TestContext.Current.CancellationToken);
        busy.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await busy.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("ops.tenant.provision_running");

        // 心跳超时视为进程中断，重试接管并补完
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(tenant => tenant.Id == created.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(tenant => tenant.UpdatedAt, TimeProvider.System.GetUtcNow().AddHours(-1)),
            TestContext.Current.CancellationToken));
        var takeover = await client.PostAsync($"/ops-api/tenants/{created.Id}/provision", content: null, TestContext.Current.CancellationToken);
        takeover.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await takeover.Content.ReadFromJsonAsync<TenantDto>(_json, TestContext.Current.CancellationToken))!.ProvisionStatus.ShouldBe(ProvisionStatuses.Succeeded);
    }

    [Fact]
    public async Task GetAndList_ReturnCreatedTenant_AndUnknownIdIs404()
    {
        var (_, created) = await CreateAsync(NewRequest());
        using var client = fixture.CreateOperatorClient();

        var detail = await client.GetFromJsonAsync<TenantDto>($"/ops-api/tenants/{created!.Id}", _json, TestContext.Current.CancellationToken);
        detail!.Name.ShouldBe("测试工厂");

        var list = await client.GetStringAsync($"/ops-api/tenants?keyword={created.AdminPhone}", TestContext.Current.CancellationToken);
        list.ShouldContain(created.Id.ToString());

        (await client.GetAsync($"/ops-api/tenants/{Guid.CreateVersion7()}", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/provision", content: null, TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var modules = await client.GetStringAsync("/ops-api/modules", TestContext.Current.CancellationToken);
        modules.ShouldContain("basedata");
    }

    [Fact]
    public async Task Endpoints_RejectTenantTokenAndAnonymous()
    {
        using var tenantClient = fixture.CreateTenantClient(Guid.CreateVersion7());
        (await tenantClient.GetAsync("/ops-api/tenants", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await tenantClient.PostAsJsonAsync("/ops-api/tenants", NewRequest(), _json, TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var anonymous = fixture.CreateAnonymousClient();
        (await anonymous.GetAsync("/ops-api/tenants", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_WritesPlatformAuditLog()
    {
        var (_, created) = await CreateAsync(NewRequest());
        using var superAdmin = fixture.CreateOperatorClient("super_admin");

        var logs = await superAdmin.GetStringAsync("/ops-api/audit-logs?action=tenant.create&pageSize=100", TestContext.Current.CancellationToken);

        logs.ShouldContain(created!.Id.ToString());
    }
}
