using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.MultiTenancy;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>租户到期与停用（BE-404，PRD F-O04、F-O07）：延期、停用、重新开启、宽限期满自动停用、到期前一个月提醒。</summary>
public sealed class TenantLifecycleTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_950_000_000;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static string NextPhone() => $"1{Interlocked.Increment(ref _phoneSeed):D10}";

    private static DateTimeOffset Now => TimeProvider.System.GetUtcNow();

    private async Task<TenantDto> CreateTenantAsync(DateTimeOffset? validUntil = null)
    {
        using var client = fixture.CreateOperatorClient();
        var request = new CreateTenantRequest("到期测试工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "到期测试工厂", null, null, null, null, null, NextPhone(), [], 10, null, "formal", null, validUntil ?? Now.AddYears(1));
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!;
    }

    /// <summary>直接改库里的有效期，模拟时间流逝。</summary>
    private async Task SetValidUntilAsync(Guid tenantId, DateTimeOffset validUntil) =>
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(tenant => tenant.Id == tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(tenant => tenant.ValidUntil, validUntil), CancellationToken));

    private async Task<TenantSweepResult> SweepAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TenantLifecycleService>().SweepAsync(CancellationToken);
    }

    private async Task<TenantDto> GetAsync(Guid tenantId)
    {
        using var client = fixture.CreateOperatorClient();
        return (await client.GetFromJsonAsync<TenantDto>($"/ops-api/tenants/{tenantId}", _json, CancellationToken))!;
    }

    private async Task<bool> IsUsableAsync(Guid tenantId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITenantAccessPolicy>().IsUsableAsync(tenantId, CancellationToken);
    }

    private async Task<string> AuditLogsAsync(string action)
    {
        using var superAdmin = fixture.CreateOperatorClient("super_admin");
        return await superAdmin.GetStringAsync($"/ops-api/audit-logs?action={action}&pageSize=100", CancellationToken);
    }

    [Fact]
    public async Task Extend_MovesValidityLater_AndWritesAuditLog()
    {
        var tenant = await CreateTenantAsync();
        var later = tenant.ValidUntil.AddDays(90);
        using var client = fixture.CreateOperatorClient();

        var response = await client.PostAsJsonAsync($"/ops-api/tenants/{tenant.Id}/extend", new ExtendTenantRequest(later), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var extended = await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken);
        extended!.ValidUntil.ShouldBe(later);
        extended.GraceEndsAt.ShouldBe(later.AddDays(15));
        (await AuditLogsAsync("tenant.extend")).ShouldContain(tenant.Id.ToString());
    }

    [Fact]
    public async Task Extend_WithNotLaterOrMissingDate_Returns400_AndUnknownTenantIs404()
    {
        var tenant = await CreateTenantAsync();
        using var client = fixture.CreateOperatorClient();

        foreach (var request in new[] { new ExtendTenantRequest(tenant.ValidUntil), new ExtendTenantRequest(tenant.ValidUntil.AddDays(-1)), new ExtendTenantRequest(null) })
        {
            var response = await client.PostAsJsonAsync($"/ops-api/tenants/{tenant.Id}/extend", request, _json, CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("validUntil");
        }

        (await GetAsync(tenant.Id)).ValidUntil.ShouldBe(tenant.ValidUntil);
        var missing = await client.PostAsJsonAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/extend", new ExtendTenantRequest(Now.AddYears(2)), _json, CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Disable_ThenEnable_ChangesAccessAndKeepsData()
    {
        var tenant = await CreateTenantAsync();
        (await IsUsableAsync(tenant.Id)).ShouldBeTrue();
        using var client = fixture.CreateOperatorClient();

        var disabled = await client.PostAsync($"/ops-api/tenants/{tenant.Id}/disable", content: null, CancellationToken);

        disabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        var stopped = await disabled.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken);
        stopped!.Status.ShouldBe(Tenant.DisabledStatus);
        stopped.DisabledReason.ShouldBe(DisableReasons.Manual);
        stopped.DisabledAt.ShouldNotBeNull();
        (await IsUsableAsync(tenant.Id)).ShouldBeFalse();
        var revokedAt = await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id).Select(item => item.SessionsRevokedAt).SingleAsync(CancellationToken));
        revokedAt.ShouldNotBeNull("停用后会话已下线并留标记");

        // 重复停用幂等，原因与时间不变
        var again = await (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/disable", content: null, CancellationToken)).Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken);
        again!.DisabledAt.ShouldBe(stopped.DisabledAt);

        var enabled = await client.PostAsync($"/ops-api/tenants/{tenant.Id}/enable", content: null, CancellationToken);

        enabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        var restored = await enabled.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken);
        restored!.Status.ShouldBe(Tenant.ActiveStatus);
        restored.DisabledAt.ShouldBeNull();
        restored.DisabledReason.ShouldBeNull();
        restored.Modules.ShouldBe(tenant.Modules);
        restored.UserLimit.ShouldBe(tenant.UserLimit);
        (await IsUsableAsync(tenant.Id)).ShouldBeTrue();

        var logs = await AuditLogsAsync("tenant.disable");
        logs.ShouldContain(tenant.Id.ToString());
        (await AuditLogsAsync("tenant.enable")).ShouldContain(tenant.Id.ToString());
    }

    [Fact]
    public async Task DisableAndEnable_UnknownTenant_Return404()
    {
        using var client = fixture.CreateOperatorClient();

        (await client.PostAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/disable", content: null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsync($"/ops-api/tenants/{Guid.CreateVersion7()}/enable", content: null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Lifecycle_Endpoints_RejectTenantTokenAndAnonymous()
    {
        var id = Guid.CreateVersion7();
        using var tenantClient = fixture.CreateTenantClient(Guid.CreateVersion7());
        using var anonymous = fixture.CreateAnonymousClient();

        foreach (var action in new[] { "extend", "disable", "enable" })
        {
            (await tenantClient.PostAsync($"/ops-api/tenants/{id}/{action}", content: null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await anonymous.PostAsync($"/ops-api/tenants/{id}/{action}", content: null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task Sweep_DisablesTenantOnlyAfterGracePeriod()
    {
        var inGrace = await CreateTenantAsync();
        var pastGrace = await CreateTenantAsync();
        var healthy = await CreateTenantAsync();
        await SetValidUntilAsync(inGrace.Id, Now.AddDays(-5));
        await SetValidUntilAsync(pastGrace.Id, Now.AddDays(-16));

        var result = await SweepAsync();

        result.Disabled.ShouldBeGreaterThanOrEqualTo(1);
        (await GetAsync(inGrace.Id)).Status.ShouldBe(Tenant.ActiveStatus, "宽限期内照常使用");
        (await GetAsync(healthy.Id)).Status.ShouldBe(Tenant.ActiveStatus);
        var stopped = await GetAsync(pastGrace.Id);
        stopped.Status.ShouldBe(Tenant.DisabledStatus);
        stopped.DisabledReason.ShouldBe(DisableReasons.Expired);
        (await IsUsableAsync(pastGrace.Id)).ShouldBeFalse();
        (await IsUsableAsync(inGrace.Id)).ShouldBeTrue();
        (await AuditLogsAsync("tenant.auto_disable")).ShouldContain(pastGrace.Id.ToString());

        // 再扫一轮：已停用的不会重复停用
        var second = await SweepAsync();
        second.Disabled.ShouldBe(0);
    }

    [Fact]
    public async Task Enable_AfterGracePeriod_Requires422UntilExtended()
    {
        var tenant = await CreateTenantAsync();
        await SetValidUntilAsync(tenant.Id, Now.AddDays(-20));
        await SweepAsync();
        (await GetAsync(tenant.Id)).Status.ShouldBe(Tenant.DisabledStatus);
        using var client = fixture.CreateOperatorClient();

        var refused = await client.PostAsync($"/ops-api/tenants/{tenant.Id}/enable", content: null, CancellationToken);

        refused.StatusCode.ShouldBe((HttpStatusCode)422);
        (await refused.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ops.tenant.expired");

        // 延期不会自动开启；延期之后再开启
        var extended = await client.PostAsJsonAsync($"/ops-api/tenants/{tenant.Id}/extend", new ExtendTenantRequest(Now.AddYears(1)), _json, CancellationToken);
        extended.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(tenant.Id)).Status.ShouldBe(Tenant.DisabledStatus);
        (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/enable", content: null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await IsUsableAsync(tenant.Id)).ShouldBeTrue();
        (await SweepAsync()).Disabled.ShouldBe(0);
        (await GetAsync(tenant.Id)).Status.ShouldBe(Tenant.ActiveStatus);
    }

    [Fact]
    public async Task Sweep_RemindsTenantAdminOncePerValidity_AndAgainAfterExtension()
    {
        var tenant = await CreateTenantAsync();
        var far = await CreateTenantAsync();
        var adminId = await AdminUserIdAsync(tenant.Id);
        await SetValidUntilAsync(tenant.Id, Now.AddDays(20));

        var first = await SweepAsync();

        first.Reminded.ShouldBeGreaterThanOrEqualTo(1);
        var messages = await MessagesOfAsync(tenant.Id, adminId);
        var reminder = messages.ShouldHaveSingleItem();
        reminder.GetProperty("titleKey").GetString().ShouldBe(TenantLifecycleService.ExpiringTitleKey);
        reminder.GetProperty("bodyKey").GetString().ShouldBe(TenantLifecycleService.ExpiringBodyKey);
        reminder.GetProperty("args").GetProperty("graceDays").GetString().ShouldBe("15");
        (await MessagesOfAsync(far.Id, await AdminUserIdAsync(far.Id))).ShouldBeEmpty("离到期还远的租户不提醒");

        // 同一个有效期只提醒一次
        (await SweepAsync()).Reminded.ShouldBe(0);
        (await MessagesOfAsync(tenant.Id, adminId)).Count.ShouldBe(1);

        // 延期后有效期变了，进入窗口时再提醒一次（新的到期日）
        await SetValidUntilAsync(tenant.Id, Now.AddDays(25));
        (await SweepAsync()).Reminded.ShouldBeGreaterThanOrEqualTo(1);
        (await MessagesOfAsync(tenant.Id, adminId)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Sweep_DoesNotRemindDisabledTenants()
    {
        var tenant = await CreateTenantAsync();
        var adminId = await AdminUserIdAsync(tenant.Id);
        await SetValidUntilAsync(tenant.Id, Now.AddDays(10));
        using var client = fixture.CreateOperatorClient();
        (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/disable", content: null, CancellationToken)).EnsureSuccessStatusCode();

        await SweepAsync();

        (await MessagesOfAsync(tenant.Id, adminId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Sweep_RetriesSessionRevocation_ForDisabledTenantsWithoutRevokedMark()
    {
        var tenant = await CreateTenantAsync();
        using var client = fixture.CreateOperatorClient();
        (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/disable", content: null, CancellationToken)).EnsureSuccessStatusCode();
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.SessionsRevokedAt, (DateTimeOffset?)null), CancellationToken));

        var result = await SweepAsync();

        result.SessionsRevoked.ShouldBeGreaterThanOrEqualTo(1);
        var marked = await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id).Select(item => item.SessionsRevokedAt).SingleAsync(CancellationToken));
        marked.ShouldNotBeNull();
    }

    [Fact]
    public async Task AccessPolicy_RejectsUnfinishedProvisioning_AndAllowsTenantsWithoutRecord()
    {
        var tenant = await CreateTenantAsync();
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ProvisionStatus, ProvisionStatuses.Failed), CancellationToken));

        (await IsUsableAsync(tenant.Id)).ShouldBeFalse();
        (await IsUsableAsync(Guid.CreateVersion7())).ShouldBeTrue("没有租户记录（开发租户、测试租户）按可用处理");
    }

    private async Task<Guid> AdminUserIdAsync(Guid tenantId) =>
        await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<Guid>($"SELECT user_id AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenantId}")
            .SingleAsync(CancellationToken));

    private async Task<List<JsonElement>> MessagesOfAsync(Guid tenantId, Guid userId)
    {
        using var client = fixture.CreateTenantClient(tenantId, userId);
        var messages = await client.GetFromJsonAsync<List<JsonElement>>("/api/kernel/messages?limit=50", _json, CancellationToken);
        return messages!;
    }

    [Fact]
    public async Task ValidityBeyondUpperBound_IsRejected_OnCreateAndExtend()
    {
        using var client = fixture.CreateOperatorClient();
        var far = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var create = new CreateTenantRequest("超长有效期", "F" + Guid.CreateVersion7().ToString("N")[^12..], "超长有效期", null, null, null, null, null, NextPhone(), [], 10, null, "formal", null, far);

        var created = await client.PostAsJsonAsync("/ops-api/tenants", create, _json, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("validUntil");

        var tenant = await CreateTenantAsync();
        var extended = await client.PostAsJsonAsync($"/ops-api/tenants/{tenant.Id}/extend", new ExtendTenantRequest(far), _json, CancellationToken);
        extended.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await GetAsync(tenant.Id)).ValidUntil.ShouldBe(tenant.ValidUntil);
    }

    [Fact]
    public async Task Enable_CompletesPendingSessionRevocation_Before_Reactivating()
    {
        var tenant = await CreateTenantAsync();
        using var client = fixture.CreateOperatorClient();
        (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/disable", content: null, CancellationToken)).EnsureSuccessStatusCode();
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.SessionsRevokedAt, (DateTimeOffset?)null), CancellationToken));

        (await client.PostAsync($"/ops-api/tenants/{tenant.Id}/enable", content: null, CancellationToken)).EnsureSuccessStatusCode();

        var marked = await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id).Select(item => item.SessionsRevokedAt).SingleAsync(CancellationToken));
        marked.ShouldNotBeNull("开启前先补做了未完成的会话下线");
        (await GetAsync(tenant.Id)).Status.ShouldBe(Tenant.ActiveStatus);
    }

    [Fact]
    public async Task Reminder_ClaimLostToInterruptedWorker_IsRetriedAfterClaimTimeout()
    {
        var tenant = await CreateTenantAsync();
        var adminId = await AdminUserIdAsync(tenant.Id);
        await SetValidUntilAsync(tenant.Id, Now.AddDays(10));

        // 另一个实例刚认领、尚未完成：本实例不重复发送
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiryReminderClaimedAt, Now), CancellationToken));
        await SweepAsync();
        (await MessagesOfAsync(tenant.Id, adminId)).ShouldBeEmpty();

        // 认领已超时（那个实例中断了）：重新认领并发送，完成后清除认领
        await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ExpiryReminderClaimedAt, Now.AddHours(-1)), CancellationToken));
        await SweepAsync();
        (await MessagesOfAsync(tenant.Id, adminId)).Count.ShouldBe(1);
        var state = await fixture.WithSystemAsync(db => db.Set<Tenant>().Where(item => item.Id == tenant.Id).Select(item => new { item.ExpiryReminderClaimedAt, item.ExpiryRemindedFor }).SingleAsync(CancellationToken));
        state.ExpiryReminderClaimedAt.ShouldBeNull();
        state.ExpiryRemindedFor.ShouldNotBeNull();
    }
}
