using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MiniExcelLib;
using MiniExcelLib.OpenXml;

namespace BaseData.IntegrationTests;

/// <summary>
/// M3 验收（QA-302）：PRD 第 8 节能力覆盖矩阵里属于 M3 的行（打印、导入导出、附件），在同一个租户里串成一条真实流程：
/// 导入物料（含错误行）→ 导出列表 → 物料标签打印 → 物料图纸与设备说明书附件。只经 HTTP 接口，对象存储用内存替身。
/// 各能力的细节用例仍在各自的测试类里（<c>ImportApiTests</c>、<c>PresetPrintTemplateTests</c>、<c>AttachmentApiTests</c> 等）。
/// </summary>
public class M3AcceptanceTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Uploads = "/api/kernel/attachments/uploads";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportExportPrintAndAttachments_WorkTogetherInOneTenant()
    {
        // 按真实开通流程建租户（预置打印模板随开通写入），用租户管理员操作
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var users = await UserTestApi.ListAsync(setup, CancellationToken);
        var adminId = users!["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
        using var client = fixture.CreateClient(tenantId, adminId, enforcePermissions: true);
        await MaterialTestData.UnitAsync(client, CancellationToken);

        // 导入：4 行里 1 行单位找不到，部分导入落 3 行，错误回执随任务给出
        var file = ImportApiTests.Workbook(
            ("物料", ["物料编码*", "物料名称*", "物料属性*", "计量单位*"], [
                ["M3-001", "支架", "自制件", "个"],
                ["M3-002", "垫片", "外购件", "个"],
                ["M3-003", "找不到单位", "外购件", "不存在"],
                ["M3-004", "螺栓", "外购件", "个"],
            ]));
        var imported = await ImportApiTests.RunAsync(client, "basedata.material", file, "partial", dryRun: false);
        imported.GetProperty("succeeded").GetInt32().ShouldBe(3);
        imported.GetProperty("failed").GetInt32().ShouldBe(1);

        var list = await ImportApiTests.QueryAsync(client, Materials);
        var items = list["items"]!.AsArray();
        var ids = items.Select(item => item!["id"]!.GetValue<Guid>()).ToList();
        ids.Count.ShouldBe(3);

        // 导出：列表导出为 xlsx，行数与列表一致，内容含刚导入的编码
        using var export = await client.PostAsJsonAsync($"{Materials}/export", new { }, CancellationToken);
        export.StatusCode.ShouldBe(HttpStatusCode.OK, await export.Content.ReadAsStringAsync(CancellationToken));
        export.Content.Headers.ContentType!.MediaType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var exported = await export.Content.ReadAsByteArrayAsync(CancellationToken);
        using var stream = new MemoryStream(exported, writable: false);
        var rows = MiniExcelV2.Importers.GetOpenXmlImporter().Query(stream, true, null, "A1", (OpenXmlConfiguration)null!, false).Cast<IDictionary<string, object?>>().ToList();
        rows.Count.ShouldBe(3);
        var text = string.Join('|', rows.SelectMany(row => row.Values.Select(value => value?.ToString())));
        text.ShouldContain("M3-001");
        text.ShouldContain("M3-004");
        text.ShouldNotContain("M3-003");

        // 打印：物料二维码标签批量渲染为 PDF
        using var print = await client.PostAsJsonAsync("/api/kernel/print/render", new { objectCode = "basedata.material", ids }, CancellationToken);
        print.StatusCode.ShouldBe(HttpStatusCode.OK, await print.Content.ReadAsStringAsync(CancellationToken));
        var pdf = await print.Content.ReadAsByteArrayAsync(CancellationToken);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");

        // 附件：物料图纸、设备说明书都走申请 → 直传 → 确认 → 短时效下载
        await UploadAndDownloadAsync(client, "basedata.material", "图纸.pdf");
        await UploadAndDownloadAsync(client, "basedata.equipment", "设备说明书.pdf");
    }

    private async Task UploadAndDownloadAsync(HttpClient client, string objectCode, string fileName)
    {
        using var request = await client.PostAsJsonAsync(Uploads, new { objectCode, fileName, size = 2048 }, CancellationToken);
        request.StatusCode.ShouldBe(HttpStatusCode.OK, await request.Content.ReadAsStringAsync(CancellationToken));
        var ticket = (await request.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        var id = ticket["id"]!.GetValue<Guid>();
        fixture.Storage.Put(new Uri(ticket["upload"]!["url"]!.GetValue<string>()).AbsolutePath.TrimStart('/'), 2048);

        using var complete = await client.PostAsync($"/api/kernel/attachments/{id}/complete", null, CancellationToken);
        complete.StatusCode.ShouldBe(HttpStatusCode.OK, await complete.Content.ReadAsStringAsync(CancellationToken));

        var download = await client.GetFromJsonAsync<JsonObject>($"/api/kernel/attachments/{id}/download-url", CancellationToken);
        download!["url"]!.GetValue<string>().ShouldNotBeNullOrEmpty();

        // 其他租户拿不到
        using var other = fixture.CreateClient();
        using var foreign = await other.GetAsync($"/api/kernel/attachments/{id}/download-url", CancellationToken);
        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
