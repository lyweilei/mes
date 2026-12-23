using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>
/// 配置包的「通知规则」分区（QA-402，PRD F-O05）。正式宿主里业务模块还没有声明通知事件，
/// 其他分区的验收（<c>ConfigPackageAcceptanceTests</c>）无法覆盖它，这里借探针模块的事件走一遍导出 → 导入。
/// </summary>
public class ConfigPackageNotificationTests(IsolationHostFixture fixture)
{
    private const string Event = "probe.item_created";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_900_000_000;

    [Fact]
    public async Task NotificationRule_IsExportedAndAppliedToAnotherTenant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = await NewTenantAsync(cancellationToken);
        var target = await NewTenantAsync(cancellationToken);

        // 源租户把该事件的通知规则改为停用（与默认不同，才算「配置过」）
        using (var admin = fixture.CreateClient(source))
        {
            using var save = await admin.SendAsync(HttpMethod.Put, $"/api/kernel/notification-rules/{Event}", new { isEnabled = false, recipients = new[] { new { kind = "owner" } } }, cancellationToken);
            save.StatusCode.ShouldBe(HttpStatusCode.OK, await save.Content.ReadAsStringAsync(cancellationToken));
        }

        using var ops = CreateOperatorClient();
        var exported = await ops.PostAsJsonAsync(
            "/ops-api/config-packages/export", new ExportConfigPackageRequest(source, "qa402n-" + Guid.CreateVersion7().ToString("N")[..16], "通知规则", "QA-402", "v1"), _json, cancellationToken);
        exported.StatusCode.ShouldBe(HttpStatusCode.Created, await exported.Content.ReadAsStringAsync(cancellationToken));
        var package = (await exported.Content.ReadFromJsonAsync<ConfigPackageDto>(_json, cancellationToken))!;
        package.Versions.Single().Sections.Single(item => item.Code == "notifications").Count.ShouldBe(1);

        var diffResponse = await ops.PostAsJsonAsync($"/ops-api/config-packages/{package.Id}/versions/1/diff", new ConfigDiffRequest(target), _json, cancellationToken);
        var diff = (await diffResponse.Content.ReadFromJsonAsync<ConfigDiffDto>(_json, cancellationToken))!;
        diff.Sections.Single(item => item.Code == "notifications").Added.ShouldBe(1);

        var applied = await ops.PostAsJsonAsync($"/ops-api/config-packages/{package.Id}/versions/1/apply", new ApplyConfigPackageRequest(target, diff.Digest), _json, cancellationToken);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(cancellationToken));

        // 目标租户的规则与源一致：已配置、停用；再对比无差异
        using var targetAdmin = fixture.CreateClient(target);
        var rule = await targetAdmin.GetAsync<JsonElement>($"/api/kernel/notification-rules/{Event}", cancellationToken);
        rule.GetProperty("isConfigured").GetBoolean().ShouldBeTrue();
        rule.GetProperty("isEnabled").GetBoolean().ShouldBeFalse();
        var after = await (await ops.PostAsJsonAsync($"/ops-api/config-packages/{package.Id}/versions/1/diff", new ConfigDiffRequest(target), _json, cancellationToken))
            .Content.ReadFromJsonAsync<ConfigDiffDto>(_json, cancellationToken);
        (after!.Added, after.Changed).ShouldBe((0, 0));
    }

    private HttpClient CreateOperatorClient()
    {
        var client = new HttpClient(fixture.CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        client.DefaultRequestHeaders.Add(Platform.Testing.TestAuthHandler.OpsRoleHeader, "operator");
        return client;
    }

    private async Task<Guid> NewTenantAsync(CancellationToken cancellationToken)
    {
        using var ops = CreateOperatorClient();
        var phone = $"1{Interlocked.Increment(ref _phoneSeed):D10}";
        var request = new CreateTenantRequest("通知规则验收工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "通知规则验收工厂", null, null, null, null, null, phone, [], 20, null, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var response = await ops.PostAsJsonAsync("/ops-api/tenants", request, _json, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, cancellationToken))!.Id;
    }
}
