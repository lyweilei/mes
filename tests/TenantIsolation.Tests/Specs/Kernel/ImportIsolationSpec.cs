using System.Data;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MiniExcelLib;
using MiniExcelLib.OpenXml;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>导入接口（BE-303）的跨租户用例：模板里的自定义字段、上传的文件、导入落下的数据与错误回执都只属于所在租户。</summary>
public sealed class ImportIsolationSpec : TenantIsolationSpec
{
    private const string Template = "/api/kernel/imports/objects/{objectCode}/template";
    private const string Import = "/api/kernel/imports/objects/{objectCode}";
    private const string Jobs = "/api/kernel/jobs";

    private static readonly string _object = $"/api/kernel/imports/objects/{ProbeModule.ItemObjectCode}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        // 模板含当前租户的可导入自定义字段：其他租户的模板里不能出现
        CrossTenantCase.Custom("GET", Template, async (owner, other, cancellationToken) =>
        {
            var label = "导入列-" + Guid.CreateVersion7().ToString("N")[^12..];
            await owner.PostAsync<JsonElement>(
                $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/fields",
                new { code = "f" + Guid.CreateVersion7().ToString("N")[^20..], type = "text", name = label, filterable = true },
                cancellationToken);

            (await DownloadTemplateAsync(owner, cancellationToken)).ShouldContain(label);
            (await DownloadTemplateAsync(other, cancellationToken)).ShouldNotContain(label);
        }),

        CrossTenantCase.Custom("POST", Import, async (owner, other, cancellationToken) =>
        {
            var first = "imp-" + Guid.CreateVersion7().ToString("N");
            var second = "imp-" + Guid.CreateVersion7().ToString("N");
            var header = await NameHeaderAsync(owner, cancellationToken);

            // 部分导入：文件内重复的一行失败（回执可下载），其余落库
            var partial = await ImportAsync(owner, XlsxBytes(header, first, second, first), "partial", dryRun: false, cancellationToken);
            var finished = await WaitFinishedAsync(owner, partial, cancellationToken);
            finished.GetProperty("status").GetString().ShouldBe("succeeded");
            var result = JsonDocument.Parse(finished.GetProperty("result").GetString()!).RootElement;
            result.GetProperty("total").GetInt32().ShouldBe(3);
            result.GetProperty("succeeded").GetInt32().ShouldBe(2);
            result.GetProperty("failed").GetInt32().ShouldBe(1);
            result.GetProperty("committed").GetBoolean().ShouldBeTrue();
            finished.GetProperty("hasResultFile").GetBoolean().ShouldBeTrue();

            var ownerItems = await owner.Http.GetStringAsync(new Uri("/api/probe/items", UriKind.Relative), cancellationToken);
            ownerItems.ShouldContain(first);
            ownerItems.ShouldContain(second);
            (await other.Http.GetStringAsync(new Uri("/api/probe/items", UriKind.Relative), cancellationToken)).ShouldNotContain(first);

            // 导入任务与回执只属于提交人所在租户
            using var foreignTask = await other.SendAsync(HttpMethod.Get, $"{Jobs}/{partial}", null, cancellationToken);
            foreignTask.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            using var foreignReceipt = await other.SendAsync(HttpMethod.Get, $"{Jobs}/{partial}/download", null, cancellationToken);
            foreignReceipt.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var receipt = await owner.GetAsync<JsonElement>($"{Jobs}/{partial}/download", cancellationToken);
            receipt.GetProperty("url").GetString()!.ShouldContain($"jobs/{owner.TenantId:N}/");

            // 试导入：只校验不落库
            var third = "imp-" + Guid.CreateVersion7().ToString("N");
            var dry = await WaitFinishedAsync(owner, await ImportAsync(owner, XlsxBytes(header, third, first), "partial", dryRun: true, cancellationToken), cancellationToken);
            var dryResult = JsonDocument.Parse(dry.GetProperty("result").GetString()!).RootElement;
            dryResult.GetProperty("succeeded").GetInt32().ShouldBe(1);
            dryResult.GetProperty("failed").GetInt32().ShouldBe(1); // first 已存在
            dryResult.GetProperty("committed").GetBoolean().ShouldBeFalse();
            (await owner.Http.GetStringAsync(new Uri("/api/probe/items", UriKind.Relative), cancellationToken)).ShouldNotContain(third);

            // 整批导入：有一行失败（first 已存在）则整批不落库
            var all = await WaitFinishedAsync(owner, await ImportAsync(owner, XlsxBytes(header, third, first), "all", dryRun: false, cancellationToken), cancellationToken);
            JsonDocument.Parse(all.GetProperty("result").GetString()!).RootElement.GetProperty("committed").GetBoolean().ShouldBeFalse();
            (await owner.Http.GetStringAsync(new Uri("/api/probe/items", UriKind.Relative), cancellationToken)).ShouldNotContain(third);

            // 唯一性按租户判定：另一租户可以导入同名数据，不会因为本租户已有同名而失败
            var foreignHeader = await NameHeaderAsync(other, cancellationToken);
            var foreign = await WaitFinishedAsync(other, await ImportAsync(other, XlsxBytes(foreignHeader, first), "partial", dryRun: false, cancellationToken), cancellationToken);
            JsonDocument.Parse(foreign.GetProperty("result").GetString()!).RootElement.GetProperty("succeeded").GetInt32().ShouldBe(1);
            (await other.Http.GetStringAsync(new Uri("/api/probe/items", UriKind.Relative), cancellationToken)).ShouldContain(first);
        }),
    ];

    private static async Task<string> DownloadTemplateAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var bytes = await client.Http.GetByteArrayAsync(new Uri($"{_object}/template", UriKind.Relative), cancellationToken);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            text.Append(await reader.ReadToEndAsync(cancellationToken));
        }

        return text.ToString();
    }

    /// <summary>模板第一个工作表里名称列的表头（去掉必填标记）。</summary>
    private static async Task<string> NameHeaderAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var bytes = await client.Http.GetByteArrayAsync(new Uri($"{_object}/template", UriKind.Relative), cancellationToken);
        using var stream = new MemoryStream(bytes);
        var header = MiniExcelV2.Importers.GetOpenXmlImporter().Query(stream, false, null!, "A1", (OpenXmlConfiguration)null!, false)
            .Cast<IDictionary<string, object?>>().First();
        return header.Values.Select(value => value?.ToString()).First(text => text is not null && text.Contains("name", StringComparison.OrdinalIgnoreCase))!.TrimEnd('*');
    }

    private static byte[] XlsxBytes(string header, params string[] names)
    {
        using var table = new DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
        table.Columns.Add(header + "*", typeof(string));
        foreach (var name in names)
        {
            table.Rows.Add(name);
        }

        using var stream = new MemoryStream();
        MiniExcelV2.Exporters.GetOpenXmlExporter().Export(stream, table, true, "Sheet1", (OpenXmlConfiguration)null!);
        return stream.ToArray();
    }

    private static async Task<Guid> ImportAsync(TenantClient client, byte[] file, string mode, bool dryRun, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", "items.xlsx");
        form.Add(new StringContent(mode), "mode");
        form.Add(new StringContent(dryRun ? "true" : "false"), "dryRun");

        using var response = await client.Http.PostAsync(new Uri(_object, UriKind.Relative), form, cancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(cancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("taskId").GetGuid();
    }

    /// <summary>轮询到任务进入终态（测试宿主进程内执行，通常几十毫秒到几秒）。</summary>
    private static async Task<JsonElement> WaitFinishedAsync(TenantClient client, Guid id, CancellationToken cancellationToken)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(30);
        while (true)
        {
            var task = await client.GetAsync<JsonElement>($"{Jobs}/{id}", cancellationToken);
            if (task.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled")
            {
                return task;
            }

            (TimeProvider.System.GetUtcNow() < deadline).ShouldBeTrue("导入任务在 30 秒内没有结束");
            await Task.Delay(50, cancellationToken);
        }
    }
}
