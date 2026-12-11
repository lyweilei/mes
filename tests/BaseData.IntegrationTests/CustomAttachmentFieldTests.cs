using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>自定义附件字段（F-K01 / F-K11，BE-110）：创建与配置、保存时的附件校验、字段级类型与大小限制、显示文件名。</summary>
public class CustomAttachmentFieldTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static readonly string[] _drawingTypes = [".pdf", ".dwg"];
    private static readonly string[] _pdfOnly = [".pdf"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateAttachmentField_StoresOptions_AndAppearsInFormSchema()
    {
        using var client = fixture.CreateClient();

        using var created = await client.PostAsJsonAsync(
            Fields,
            new { code = "drawing", type = "attachment", name = "图纸", attachment = new { maxCount = 3, accept = _drawingTypes, maxSizeMb = 10 } },
            CancellationToken);

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var form = await client.GetFromJsonAsync<JsonObject>("/api/kernel/form-schemas/basedata.material?mode=create", CancellationToken);
        var field = form!["fields"]!.AsArray().Single(item => item!["key"]!.GetValue<string>() == "ext.drawing")!;
        field["type"]!.GetValue<string>().ShouldBe("attachment");
        field["attachment"]!["maxCount"]!.GetValue<int>().ShouldBe(3);
        field["attachment"]!["maxSizeMb"]!.GetValue<int>().ShouldBe(10);
    }

    [Fact]
    public async Task CreateAttachmentField_WithInvalidOptions_ReturnsValidationError()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(
            Fields, new { code = "drawing", type = "attachment", name = "图纸", attachment = new { maxCount = 99 } }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(CancellationToken));
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("attachment.maxCount");
    }

    [Fact]
    public async Task SaveMaterial_ChecksAttachments_AndShowsFileNames()
    {
        using var client = fixture.CreateClient();
        using var field = await client.PostAsJsonAsync(
            Fields, new { code = "drawing", type = "attachment", name = "图纸", attachment = new { maxCount = 2, accept = _pdfOnly } }, CancellationToken);
        field.EnsureSuccessStatusCode();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var pdf = await UploadAsync(client, "图纸.pdf", 100);
        var dwg = await UploadAsync(client, "装配.dwg", 100);
        var pending = (await RequestAsync(client, "未传.pdf", 100))["id"]!.GetValue<Guid>();

        await ShouldRejectAsync(client, "M-1", uom, [Guid.CreateVersion7()], "validation.reference_invalid");
        await ShouldRejectAsync(client, "M-2", uom, [pending], "validation.reference_invalid");
        await ShouldRejectAsync(client, "M-3", uom, [dwg], "validation.attachment_type");
        await ShouldRejectAsync(client, "M-4", uom, [pdf, pdf], "validation.option_invalid");

        using var ok = await client.PostAsJsonAsync(
            Materials, Values(new { code = "M-5", name = "b", materialType = "self_made", uomId = uom, ext = new { drawing = new[] { pdf } } }), CancellationToken);
        ok.StatusCode.ShouldBe(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync(CancellationToken));
        var created = await ok.Content.ReadFromJsonAsync<JsonObject>(CancellationToken);
        created!["display"]!["ext.drawing"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["图纸.pdf"]);

        using var query = await client.PostAsJsonAsync(Materials + "/query", new { }, CancellationToken);
        query.StatusCode.ShouldBe(HttpStatusCode.OK, await query.Content.ReadAsStringAsync(CancellationToken));
        var row = (await query.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["items"]!.AsArray().Single()!;
        row["display"]!["ext.drawing"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["图纸.pdf"]);
    }

    [Fact]
    public async Task OtherTenantAttachment_IsTreatedAsMissing()
    {
        using var owner = fixture.CreateClient();
        using var other = fixture.CreateClient();
        (await owner.PostAsJsonAsync(Fields, new { code = "drawing", type = "attachment", name = "图纸" }, CancellationToken)).EnsureSuccessStatusCode();
        (await other.PostAsJsonAsync(Fields, new { code = "drawing", type = "attachment", name = "图纸" }, CancellationToken)).EnsureSuccessStatusCode();
        var uom = await MaterialTestData.UnitAsync(other, CancellationToken);
        var foreign = await UploadAsync(owner, "a.pdf", 10);

        await ShouldRejectAsync(other, "M-1", uom, [foreign], "validation.reference_invalid");
    }

    private static async Task ShouldRejectAsync(HttpClient client, string code, Guid uom, Guid[] ids, string expected)
    {
        using var response = await client.PostAsJsonAsync(
            Materials, Values(new { code, name = "x", materialType = "self_made", uomId = uom, ext = new { drawing = ids } }), CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(CancellationToken));
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        body.ShouldContain("ext.drawing");
        body.ShouldContain(expected);
    }

    private static async Task<JsonObject> RequestAsync(HttpClient client, string fileName, long size)
    {
        using var response = await client.PostAsJsonAsync("/api/kernel/attachments/uploads", new { objectCode = "basedata.material", fileName, size }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    /// <summary>申请 → 把对象放进内存存储（模拟浏览器直传）→ 确认，返回附件 ID。</summary>
    private async Task<Guid> UploadAsync(HttpClient client, string fileName, long size)
    {
        var ticket = await RequestAsync(client, fileName, size);
        var id = ticket["id"]!.GetValue<Guid>();
        var key = KeyOf(ticket["upload"]!["url"]!.GetValue<string>());
        fixture.Storage.Put(key, size);
        using var complete = await client.PostAsync($"/api/kernel/attachments/{id}/complete", null, CancellationToken);
        complete.StatusCode.ShouldBe(HttpStatusCode.OK, await complete.Content.ReadAsStringAsync(CancellationToken));
        return id;
    }

    /// <summary>内存存储的预签名地址形如 <c>http://storage.test/{key}?upload</c>。</summary>
    private static string KeyOf(string url) => new Uri(url).AbsolutePath.TrimStart('/');

    private static object Values(object values) => new { values };
}
