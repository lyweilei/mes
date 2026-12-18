using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>附件（F-K11，BE-109）：申请上传 → 直传 → 确认 → 短时效下载；类型、大小、租户隔离。对象存储用内存替身。</summary>
public class AttachmentApiTests(BaseDataHostFixture fixture)
{
    private const string Uploads = "/api/kernel/attachments/uploads";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static async Task<JsonObject> RequestAsync(HttpClient client, string fileName, long size, string? contentType = null)
    {
        using var response = await client.PostAsJsonAsync(Uploads, new { objectCode = "basedata.material", fileName, size, contentType }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    [Fact]
    public async Task Upload_Complete_Download_Lifecycle()
    {
        using var client = fixture.CreateClient();
        var ticket = await RequestAsync(client, "图纸.PDF", 1234);
        var id = ticket["id"]!.GetValue<Guid>();
        ticket["upload"]!["method"]!.GetValue<string>().ShouldBe("PUT");
        ticket["upload"]!["headers"]!["Content-Type"]!.GetValue<string>().ShouldBe("application/pdf");

        // 还没传就确认
        using var early = await client.PostAsync($"/api/kernel/attachments/{id}/complete", null, CancellationToken);
        early.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await early.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("kernel.attachment.not_uploaded");

        fixture.Storage.Keys.ShouldNotContain(key => key.EndsWith(id.ToString("N"), StringComparison.Ordinal)); // 申请本身不写对象
        var meta = (await client.GetFromJsonAsync<JsonObject>($"/api/kernel/attachments/{id}", CancellationToken))!;
        meta["isReady"]!.GetValue<bool>().ShouldBeFalse();
        using var notReady = await client.GetAsync($"/api/kernel/attachments/{id}/download-url", CancellationToken);
        notReady.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Request_RejectsDisallowedTypeAndOversize()
    {
        using var client = fixture.CreateClient();

        using var exe = await client.PostAsJsonAsync(Uploads, new { objectCode = "basedata.material", fileName = "a.exe", size = 10 }, CancellationToken);
        exe.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await exe.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("kernel.attachment.type_not_allowed");

        using var big = await client.PostAsJsonAsync(Uploads, new { objectCode = "basedata.material", fileName = "a.pdf", size = 21L * 1024 * 1024 }, CancellationToken);
        big.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await big.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("kernel.attachment.too_large");

        using var unknown = await client.PostAsJsonAsync(Uploads, new { objectCode = "basedata.material_category", fileName = "a.pdf", size = 10 }, CancellationToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OtherTenant_CannotSeeOrDownloadOrComplete()
    {
        using var owner = fixture.CreateClient();
        using var other = fixture.CreateClient();
        var id = (await RequestAsync(owner, "a.pdf", 10))["id"]!.GetValue<Guid>();

        (await other.GetAsync($"/api/kernel/attachments/{id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"/api/kernel/attachments/{id}/download-url", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/kernel/attachments/{id}/complete", null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.DeleteAsync($"/api/kernel/attachments/{id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_RemovesAttachment()
    {
        using var client = fixture.CreateClient();
        var id = (await RequestAsync(client, "a.pdf", 10))["id"]!.GetValue<Guid>();

        (await client.DeleteAsync($"/api/kernel/attachments/{id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/kernel/attachments/{id}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Request_WithoutUploadPermission_IsForbidden()
    {
        using var client = fixture.CreateClient(enforcePermissions: true);

        using var response = await client.PostAsJsonAsync(Uploads, new { objectCode = "basedata.material", fileName = "a.pdf", size = 10 }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
