using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>附件接口（BE-109）的跨租户用例：其他租户查不到、确认不了、拿不到下载地址、删不掉本租户的附件。</summary>
public sealed class AttachmentIsolationSpec : TenantIsolationSpec
{
    private const string Attachment = "/api/kernel/attachments/{id:guid}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", "/api/kernel/attachments/uploads", async (owner, other, cancellationToken) =>
        {
            var created = await CreateAsync(owner, cancellationToken);

            // 申请只落在申请人租户；另一租户读不到
            using var read = await other.SendAsync(HttpMethod.Get, $"/api/kernel/attachments/{created}", null, cancellationToken);
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.NotFound("POST", "/api/kernel/attachments/{id:guid}/complete", async (owner, cancellationToken) =>
            new CrossTenantRequest($"/api/kernel/attachments/{await CreateAsync(owner, cancellationToken)}/complete")),

        CrossTenantCase.NotFound("GET", Attachment, async (owner, cancellationToken) =>
            new CrossTenantRequest($"/api/kernel/attachments/{await CreateAsync(owner, cancellationToken)}")),

        CrossTenantCase.NotFound("GET", "/api/kernel/attachments/{id:guid}/download-url", async (owner, cancellationToken) =>
            new CrossTenantRequest($"/api/kernel/attachments/{await CreateAsync(owner, cancellationToken)}/download-url")),

        CrossTenantCase.NotFound("DELETE", Attachment, async (owner, cancellationToken) =>
            new CrossTenantRequest($"/api/kernel/attachments/{await CreateAsync(owner, cancellationToken)}")),
    ];

    private static async Task<Guid> CreateAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var ticket = await client.PostAsync<JsonElement>(
            "/api/kernel/attachments/uploads",
            new { objectCode = "basedata.material", fileName = "a.pdf", size = 10 },
            cancellationToken);
        return ticket.GetProperty("id").GetGuid();
    }
}
