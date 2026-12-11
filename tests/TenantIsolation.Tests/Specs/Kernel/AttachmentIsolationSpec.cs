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

        // 测试里无法直传对象：本租户确认得到「尚未上传」(422)，其他租户则必须是 404
        CrossTenantCase.Custom("POST", "/api/kernel/attachments/{id:guid}/complete", async (owner, other, cancellationToken) =>
        {
            var id = await CreateAsync(owner, cancellationToken);
            using var own = await owner.SendAsync(HttpMethod.Post, $"/api/kernel/attachments/{id}/complete", null, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            using var foreign = await other.SendAsync(HttpMethod.Post, $"/api/kernel/attachments/{id}/complete", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.NotFound("GET", Attachment, async (owner, cancellationToken) =>
            new CrossTenantRequest($"/api/kernel/attachments/{await CreateAsync(owner, cancellationToken)}")),

        // 未上传完成的附件对本租户也是 404，故先确认元信息本租户可读、其他租户不可读，再核对下载地址
        CrossTenantCase.Custom("GET", "/api/kernel/attachments/{id:guid}/download-url", async (owner, other, cancellationToken) =>
        {
            var id = await CreateAsync(owner, cancellationToken);
            using var own = await owner.SendAsync(HttpMethod.Get, $"/api/kernel/attachments/{id}", null, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var foreign = await other.SendAsync(HttpMethod.Get, $"/api/kernel/attachments/{id}/download-url", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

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
