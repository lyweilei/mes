using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Modularity;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>模块开通与功能开关（BE-403，PRD F-O02）：未开通的模块接口拒绝、菜单隐藏，加购即时生效；功能开关按租户设置。</summary>
public sealed class TenantSubscriptionTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_970_000_000;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string NextPhone() => $"1{Interlocked.Increment(ref _phoneSeed):D10}";

    private async Task<TenantDto> CreateTenantAsync()
    {
        using var client = fixture.CreateOperatorClient();
        var request = new CreateTenantRequest("模块测试工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "模块测试工厂", null, null, null, null, null, NextPhone(), [], 10, null, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!;
    }

    private async Task<Guid> AdminUserIdAsync(Guid tenantId) =>
        await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<Guid>($"SELECT user_id AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenantId} LIMIT 1")
            .FirstAsync(CancellationToken));

    /// <summary>直接清空开通的模块，模拟「必选模块之外的模块未开通」（必选模块只有基础资料，接口层无法去掉它）。</summary>
    private Task<int> SetModulesAsync(Guid tenantId, string[] modules) =>
        fixture.WithSystemAsync(db => db.Set<Tenant>().Where(tenant => tenant.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.Modules, modules), CancellationToken));

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task ModuleNotEnabled_RejectsApiWith403_AndEnablingTakesEffectImmediately()
    {
        var tenant = await CreateTenantAsync();
        var admin = await AdminUserIdAsync(tenant.Id);
        using var client = fixture.CreateTenantClient(tenant.Id, admin);

        // 开通了基础资料：租户管理员可以访问
        (await client.GetAsync("/api/basedata/units/lookup", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await SetModulesAsync(tenant.Id, []);
        var denied = await client.GetAsync("/api/basedata/units/lookup", CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(denied)).ShouldBe("tenant.module.not_enabled");

        // 运营加购后下一个请求即生效，无需重新登录
        using var ops = fixture.CreateOperatorClient();
        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/modules", new UpdateTenantModulesRequest(["basedata"]), _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/api/basedata/units/lookup", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ModuleNotEnabled_OnlyAffectsThatTenant()
    {
        var closed = await CreateTenantAsync();
        var open = await CreateTenantAsync();
        await SetModulesAsync(closed.Id, []);

        using var openClient = fixture.CreateTenantClient(open.Id, await AdminUserIdAsync(open.Id));
        (await openClient.GetAsync("/api/basedata/units/lookup", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Menus_HideModulesThatAreNotEnabled()
    {
        var tenant = await CreateTenantAsync();
        using var client = fixture.CreateTenantClient(tenant.Id, await AdminUserIdAsync(tenant.Id));

        var before = await client.GetFromJsonAsync<List<MenuNode>>("/api/kernel/menus", _json, CancellationToken);
        Flatten(before!).ShouldContain(code => code.StartsWith("basedata.", StringComparison.Ordinal));

        await SetModulesAsync(tenant.Id, []);
        var after = await client.GetFromJsonAsync<List<MenuNode>>("/api/kernel/menus", _json, CancellationToken);
        Flatten(after!).ShouldNotContain(code => code.StartsWith("basedata.", StringComparison.Ordinal));
        Flatten(after!).ShouldContain(code => code.StartsWith("kernel.", StringComparison.Ordinal)); // 内核菜单不属于任何模块
    }

    private static IEnumerable<string> Flatten(IEnumerable<MenuNode> nodes) =>
        nodes.SelectMany(node => new[] { node.Code }.Concat(Flatten(node.Children)));

    [Fact]
    public async Task UpdateModules_UnknownModule_Returns400()
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/modules", new UpdateTenantModulesRequest(["no_such_module"]), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("modules");
    }

    private static async Task<int> UnitCountAsync(HttpClient client)
    {
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/basedata/units/lookup", CancellationToken));
        return document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.GetArrayLength() : document.RootElement.GetProperty("items").GetArrayLength();
    }

    [Fact]
    public async Task SyncInitData_RestoresMissingPresetData_WithoutDuplicatingAdmin_AndWritesAuditLog()
    {
        var tenant = await CreateTenantAsync();
        var admin = await AdminUserIdAsync(tenant.Id);
        using var client = fixture.CreateTenantClient(tenant.Id, admin);
        var before = await UnitCountAsync(client);
        before.ShouldBeGreaterThan(0);
        await fixture.WithSystemAsync(db => db.Database.ExecuteSqlAsync($"DELETE FROM basedata.unit WHERE tenant_id = {tenant.Id}", CancellationToken));
        (await UnitCountAsync(client)).ShouldBe(0);
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PostAsync($"/ops-api/tenants/{tenant.Id}/sync-init-data", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        (await UnitCountAsync(client)).ShouldBe(before);
        var accounts = await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenant.Id}").FirstAsync(CancellationToken));
        accounts.ShouldBe(1);
        using var superAdmin = fixture.CreateOperatorClient("super_admin");
        (await superAdmin.GetStringAsync("/ops-api/audit-logs?action=tenant.init_data_sync&pageSize=100", CancellationToken)).ShouldContain(tenant.Id.ToString());
    }

    [Fact]
    public async Task SyncInitData_NotProvisionedOrUnknownTenant_Returns422Or404()
    {
        var tenant = await CreateTenantAsync();
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ProvisionStatus, ProvisionStatuses.Failed), CancellationToken));
        using var ops = fixture.CreateOperatorClient();

        var notReady = await ops.PostAsync($"/ops-api/tenants/{tenant.Id}/sync-init-data", null, CancellationToken);
        var unknown = await ops.PostAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/sync-init-data", null, CancellationToken);

        notReady.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorCodeAsync(notReady)).ShouldBe("ops.tenant.not_ready");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SyncAllInitData_CoversProvisionedTenants_AndReportsNoFailures()
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PostAsync("/ops-api/tenants/sync-init-data", null, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var result = (await response.Content.ReadFromJsonAsync<SyncInitDataResult>(_json, CancellationToken))!;
        result.Total.ShouldBeGreaterThanOrEqualTo(1);
        result.Failures.ShouldBeEmpty();
        result.Succeeded.ShouldBe(result.Total);
        (await fixture.CreateAnonymousClient().PostAsync("/ops-api/tenants/sync-init-data", null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        tenant.Id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task UpdateModules_KeepsRequiredModule_AndWritesAuditLog()
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/modules", new UpdateTenantModulesRequest([]), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!.Modules.ShouldContain("basedata");
        using var superAdmin = fixture.CreateOperatorClient("super_admin");
        (await superAdmin.GetStringAsync("/ops-api/audit-logs?action=tenant.modules_update&pageSize=100", CancellationToken)).ShouldContain(tenant.Id.ToString());
    }

    [Fact]
    public async Task UpdateModules_TenantNotProvisioned_Returns422()
    {
        var tenant = await CreateTenantAsync();
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ProvisionStatus, ProvisionStatuses.Failed), CancellationToken));
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/modules", new UpdateTenantModulesRequest(["basedata"]), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ErrorCodeAsync(response)).ShouldBe("ops.tenant.not_ready");
    }

    [Fact]
    public async Task UpdateModulesAndFeatures_UnknownTenant_Returns404()
    {
        using var ops = fixture.CreateOperatorClient();

        (await ops.PutAsJsonAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/modules", new UpdateTenantModulesRequest([]), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ops.PutAsJsonAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/features", new UpdateTenantFeaturesRequest([]), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Features_SetPerTenant_AreVisibleToThatTenantOnly()
    {
        var tenant = await CreateTenantAsync();
        var other = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/features", new UpdateTenantFeaturesRequest(["beta.new_board", "beta.new_board", "alpha_x"]), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!.Features.ShouldBe(["alpha_x", "beta.new_board"]);

        using var client = fixture.CreateTenantClient(tenant.Id, await AdminUserIdAsync(tenant.Id));
        (await client.GetFromJsonAsync<List<string>>("/api/kernel/features", _json, CancellationToken)).ShouldBe(["alpha_x", "beta.new_board"]);
        using var otherClient = fixture.CreateTenantClient(other.Id, await AdminUserIdAsync(other.Id));
        (await otherClient.GetFromJsonAsync<List<string>>("/api/kernel/features", _json, CancellationToken)).ShouldBeEmpty();

        // 整体替换：清空后即关闭
        await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/features", new UpdateTenantFeaturesRequest([]), _json, CancellationToken);
        (await client.GetFromJsonAsync<List<string>>("/api/kernel/features", _json, CancellationToken)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Beta")]
    [InlineData("1abc")]
    [InlineData("has space")]
    [InlineData("")]
    public async Task Features_InvalidKey_Returns400(string key)
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/features", new UpdateTenantFeaturesRequest([key]), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Features_RequireOperator()
    {
        var tenant = await CreateTenantAsync();
        using var tenantClient = fixture.CreateTenantClient(tenant.Id, await AdminUserIdAsync(tenant.Id));
        using var anonymous = fixture.CreateAnonymousClient();

        (await tenantClient.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/features", new UpdateTenantFeaturesRequest(["x"]), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await anonymous.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/modules", new UpdateTenantModulesRequest([]), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UpdateUserLimit_ChangesLimit_AndLimitTakesEffectImmediately()
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/user-limit", new UpdateTenantUserLimitRequest(25), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!.UserLimit.ShouldBe(25);
        var stored = await fixture.WithSystemAsync(db => db.Set<Tenant>().AsNoTracking().Where(item => item.Id == tenant.Id).Select(item => item.UserLimit).SingleAsync(CancellationToken));
        stored.ShouldBe(25);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_001)]
    public async Task UpdateUserLimit_OutOfRange_Returns400(int limit)
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        var response = await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/user-limit", new UpdateTenantUserLimitRequest(limit), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateUserLimit_MissingValue_Returns400_AndUnknownTenant_Returns404()
    {
        var tenant = await CreateTenantAsync();
        using var ops = fixture.CreateOperatorClient();

        (await ops.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/user-limit", new UpdateTenantUserLimitRequest(null), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ops.PutAsJsonAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/user-limit", new UpdateTenantUserLimitRequest(5), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateUserLimit_RequiresOperator()
    {
        var tenant = await CreateTenantAsync();
        using var tenantClient = fixture.CreateTenantClient(tenant.Id, await AdminUserIdAsync(tenant.Id));
        using var anonymous = fixture.CreateAnonymousClient();

        (await tenantClient.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/user-limit", new UpdateTenantUserLimitRequest(5), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await anonymous.PutAsJsonAsync($"/ops-api/tenants/{tenant.Id}/user-limit", new UpdateTenantUserLimitRequest(5), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
