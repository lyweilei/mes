using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>通知规则（BE-204）：默认规则、配置接收人、停用、校验与乐观并发。</summary>
public class NotificationRuleTests(IsolationHostFixture fixture)
{
    private const string Rules = "/api/kernel/notification-rules";
    private const string Event = "probe.item_created";

    [Fact]
    public async Task Unconfigured_UsesDefault_NotifyingTheOwner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var user = await CreateOwnerClientAsync(cancellationToken);

        var rule = await user.GetAsync<JsonElement>($"{Rules}/{Event}", cancellationToken);
        rule.GetProperty("isConfigured").GetBoolean().ShouldBeFalse();
        rule.GetProperty("recipients")[0].GetProperty("kind").GetString().ShouldBe("owner");

        (await TriggerAsync(user, cancellationToken)).ShouldBe(1);
        (await user.GetAsync<JsonElement>("/api/kernel/messages/unread-count", cancellationToken)).GetProperty("count").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task DisabledRule_SendsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var user = await CreateOwnerClientAsync(cancellationToken);

        using var save = await user.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = false, recipients = new[] { new { kind = "owner" } } }, cancellationToken);
        save.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await TriggerAsync(user, cancellationToken)).ShouldBe(0);
    }

    [Fact]
    public async Task EmptyRecipients_SendsNothing_AndSecondSaveNeedsVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var user = await CreateOwnerClientAsync(cancellationToken);

        using var first = await user.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = Array.Empty<object>() }, cancellationToken);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var saved = await first.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        (await TriggerAsync(user, cancellationToken)).ShouldBe(0);

        using var withoutVersion = await user.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = Array.Empty<object>() }, cancellationToken);
        withoutVersion.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var version = saved.GetProperty("version").GetInt64();
        using var ok = await user.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = new[] { new { kind = "owner" } }, version }, cancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var stale = await user.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = Array.Empty<object>(), version }, cancellationToken);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TriggerAsync(user, cancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task InvalidRecipients_AreRejected_AndUnknownEventIs404()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var user = await CreateOwnerClientAsync(cancellationToken);

        using var missingUser = await user.SendAsync(
            HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = new[] { new { kind = "user", userId = Guid.CreateVersion7() } } }, cancellationToken);
        missingUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var missingRole = await user.SendAsync(
            HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = new[] { new { kind = "role", roleId = Guid.CreateVersion7() } } }, cancellationToken);
        missingRole.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var badKind = await user.SendAsync(
            HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = true, recipients = new[] { new { kind = "everyone" } } }, cancellationToken);
        badKind.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var unknown = await user.SendAsync(HttpMethod.Get, $"{Rules}/no.such_event", null, cancellationToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>负责人必须是租户内启用的用户：先建一个用户，再以他的身份操作。</summary>
    private async Task<TenantClient> CreateOwnerClientAsync(CancellationToken cancellationToken)
    {
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        var created = await admin.PostAsync<JsonElement>(
            "/api/basedata/users",
            new { values = new { account = "U-" + Guid.CreateVersion7().ToString("N")[^20..], name = "负责人", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) } },
            cancellationToken);
        return fixture.CreateClient(tenant, created.GetProperty("id").GetGuid());
    }

    private static async Task<int> TriggerAsync(TenantClient client, CancellationToken cancellationToken) =>
        (await client.PostAsync<JsonElement>("/api/probe/trigger-notification", new { }, cancellationToken)).GetProperty("sent").GetInt32();
}
