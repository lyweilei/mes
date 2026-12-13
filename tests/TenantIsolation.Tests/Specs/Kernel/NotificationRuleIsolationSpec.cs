using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>通知规则接口（BE-204）的跨租户用例：规则按租户保存，一个租户的配置不影响另一个租户。</summary>
public sealed class NotificationRuleIsolationSpec : TenantIsolationSpec
{
    private const string Rules = "/api/kernel/notification-rules";
    private const string Event = "probe.item_created";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("PUT", Rules + "/{eventCode}", async (owner, other, cancellationToken) =>
        {
            await SaveDisabledAsync(owner, cancellationToken);

            var theirs = await other.GetAsync<JsonElement>($"{Rules}/{Event}", cancellationToken);
            theirs.GetProperty("isConfigured").GetBoolean().ShouldBeFalse();
            theirs.GetProperty("isEnabled").GetBoolean().ShouldBeTrue();
        }),

        CrossTenantCase.Custom("GET", Rules + "/{eventCode}", async (owner, other, cancellationToken) =>
        {
            await SaveDisabledAsync(owner, cancellationToken);

            (await owner.GetAsync<JsonElement>($"{Rules}/{Event}", cancellationToken)).GetProperty("isEnabled").GetBoolean().ShouldBeFalse();
            (await other.GetAsync<JsonElement>($"{Rules}/{Event}", cancellationToken)).GetProperty("isConfigured").GetBoolean().ShouldBeFalse();
        }),

        CrossTenantCase.Custom("GET", Rules + "/", async (owner, other, cancellationToken) =>
        {
            await SaveDisabledAsync(owner, cancellationToken);

            var theirs = await other.GetAsync<JsonElement>(Rules + "/", cancellationToken);
            theirs.EnumerateArray().First(item => item.GetProperty("eventCode").GetString() == Event).GetProperty("isConfigured").GetBoolean().ShouldBeFalse();
        }),
    ];

    private static async Task SaveDisabledAsync(TenantClient client, CancellationToken cancellationToken)
    {
        using var response = await client.SendAsync(HttpMethod.Put, $"{Rules}/{Event}", new { isEnabled = false, recipients = Array.Empty<object>() }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
