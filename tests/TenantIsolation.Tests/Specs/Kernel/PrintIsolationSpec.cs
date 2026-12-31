using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>打印接口（BE-302）的跨租户用例：模板、渲染用的记录、后台打印任务都只属于所在租户。</summary>
public sealed class PrintIsolationSpec : TenantIsolationSpec
{
    private const string Templates = "/api/kernel/print/objects/{objectCode}/templates";
    private const string Template = "/api/kernel/print/templates/{id:guid}";
    private const string Fields = "/api/kernel/print/objects/{objectCode}/fields";
    private const string Copy = "/api/kernel/print/templates/{id:guid}/copy";
    private const string SetDefault = "/api/kernel/print/templates/{id:guid}/default";
    private const string Export = "/api/kernel/print/templates/{id:guid}/export";
    private const string Import = "/api/kernel/print/objects/{objectCode}/templates/import";
    private const string Preview = "/api/kernel/print/objects/{objectCode}/preview";
    private const string Jobs = "/api/kernel/jobs";

    private static readonly string _object = $"/api/kernel/print/objects/{ProbeModule.ItemObjectCode}";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.NotListed("GET", Templates, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"{_object}/templates", Marker: created.Name);
        }),

        CrossTenantCase.Custom("POST", Templates, async (owner, other, cancellationToken) =>
        {
            var name = UniqueName();
            var created = await CreateTemplateAsync(owner, name, cancellationToken);

            // 其他租户看不到；同名、同样设为默认的模板在另一租户内互不冲突
            var list = await other.Http.GetStringAsync(new Uri($"{_object}/templates", UriKind.Relative), cancellationToken);
            list.ShouldNotContain(name);
            var same = await CreateTemplateAsync(other, name, cancellationToken);
            same.Id.ShouldNotBe(created.Id);

            // 把被降级的旧模板重新设为默认：降级须先于升级落库，否则撞唯一索引 ux_print_template_default
            var second = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            var current = JsonDocument.Parse(await owner.Http.GetStringAsync(new Uri($"/api/kernel/print/templates/{created.Id}", UriKind.Relative), cancellationToken)).RootElement;
            current.GetProperty("isDefault").GetBoolean().ShouldBeFalse();
            using var promote = await owner.SendAsync(HttpMethod.Put, $"/api/kernel/print/templates/{created.Id}", Body(name, current.GetProperty("version").GetInt64()), cancellationToken);
            promote.StatusCode.ShouldBe(HttpStatusCode.OK);
            var demoted = JsonDocument.Parse(await owner.Http.GetStringAsync(new Uri($"/api/kernel/print/templates/{second.Id}", UriKind.Relative), cancellationToken)).RootElement;
            demoted.GetProperty("isDefault").GetBoolean().ShouldBeFalse();

            // 名称首尾空白会被去掉再存：改名为「已有名称 + 空格」要报重名，而不是撞唯一索引
            var latest = JsonDocument.Parse(await owner.Http.GetStringAsync(new Uri($"/api/kernel/print/templates/{second.Id}", UriKind.Relative), cancellationToken)).RootElement;
            using var clash = await owner.SendAsync(HttpMethod.Put, $"/api/kernel/print/templates/{second.Id}", Body(" " + name + " ", latest.GetProperty("version").GetInt64()), cancellationToken);
            clash.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }),

        CrossTenantCase.NotFound("GET", Template, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}", Marker: created.Name);
        }),

        CrossTenantCase.NotFound("PUT", Template, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}", Body(created.Name + "改", created.Version), Marker: created.Name);
        }),

        CrossTenantCase.NotFound("DELETE", Template, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}");
        }),

        CrossTenantCase.NotFound("POST", Copy, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}/copy", new { }, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("POST", SetDefault, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}/default", new { }, Marker: created.Name);
        }),

        CrossTenantCase.NotFound("GET", Export, async (owner, cancellationToken) =>
        {
            var created = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            return new CrossTenantRequest($"/api/kernel/print/templates/{created.Id}/export", Marker: created.Name);
        }),

        // 导入落在调用者所在租户：导入后只有本租户看得到
        CrossTenantCase.Custom("POST", Import, async (owner, other, cancellationToken) =>
        {
            var name = UniqueName();
            using var imported = await owner.SendAsync(HttpMethod.Post, $"{_object}/templates/import", new { format = 1, name, layout = Layout() }, cancellationToken);
            imported.StatusCode.ShouldBe(HttpStatusCode.Created);
            (await owner.Http.GetStringAsync(new Uri($"{_object}/templates", UriKind.Relative), cancellationToken)).ShouldContain(name);
            (await other.Http.GetStringAsync(new Uri($"{_object}/templates", UriKind.Relative), cancellationToken)).ShouldNotContain(name);
        }),

        // 设计器字段清单含租户自定义字段：本租户新增的字段不能出现在其他租户的清单里
        CrossTenantCase.Custom("GET", Fields, async (owner, other, cancellationToken) =>
        {
            var code = "p" + Guid.CreateVersion7().ToString("N")[^20..];
            await owner.PostAsync<JsonElement>(
                $"/api/kernel/business-objects/{ProbeModule.ItemObjectCode}/fields",
                new { code, type = "text", name = UniqueName() },
                cancellationToken);

            (await owner.Http.GetStringAsync(new Uri($"{_object}/fields", UriKind.Relative), cancellationToken)).ShouldContain($"ext.{code}");
            (await other.Http.GetStringAsync(new Uri($"{_object}/fields", UriKind.Relative), cancellationToken)).ShouldNotContain($"ext.{code}");
        }),

        CrossTenantCase.Custom("POST", Preview, async (owner, other, cancellationToken) =>
        {
            var item = await CreateItemAsync(owner, cancellationToken);

            using var own = await owner.SendAsync(HttpMethod.Post, $"{_object}/preview", new { layout = Layout(), recordId = item }, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var foreign = await other.SendAsync(HttpMethod.Post, $"{_object}/preview", new { layout = Layout(), recordId = item }, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.Custom("POST", "/api/kernel/print/render", async (owner, other, cancellationToken) =>
        {
            var item = await CreateItemAsync(owner, cancellationToken);
            var template = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            var foreignTemplate = await CreateTemplateAsync(other, UniqueName(), cancellationToken);

            using var own = await owner.SendAsync(HttpMethod.Post, "/api/kernel/print/render", Render(item, template.Id), cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.OK);
            own.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
            (await own.Content.ReadAsByteArrayAsync(cancellationToken)).Length.ShouldBeGreaterThan(500);

            // 其他租户：用别人的记录 ID（自己的模板）、或用别人的模板 ID，都是 404，不会印出任何内容
            using var foreignRecord = await other.SendAsync(HttpMethod.Post, "/api/kernel/print/render", Render(item, foreignTemplate.Id), cancellationToken);
            foreignRecord.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            using var foreignTemplateResponse = await other.SendAsync(HttpMethod.Post, "/api/kernel/print/render", Render(await CreateItemAsync(other, cancellationToken), template.Id), cancellationToken);
            foreignTemplateResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.Custom("POST", "/api/kernel/print/render-jobs", async (owner, other, cancellationToken) =>
        {
            var item = await CreateItemAsync(owner, cancellationToken);
            var template = await CreateTemplateAsync(owner, UniqueName(), cancellationToken);
            var foreignTemplate = await CreateTemplateAsync(other, UniqueName(), cancellationToken);

            var accepted = await owner.PostAsync<JsonElement>("/api/kernel/print/render-jobs", Render(item, template.Id), cancellationToken);
            var finished = await WaitFinishedAsync(owner, accepted.GetProperty("taskId").GetGuid(), cancellationToken);
            finished.GetProperty("status").GetString().ShouldBe("succeeded");

            // 别人的模板：提交时就是 404；别人的记录：任务在其租户内执行，读不到记录，任务失败且没有结果文件
            using var foreignTemplateResponse = await other.SendAsync(HttpMethod.Post, "/api/kernel/print/render-jobs", Render(item, template.Id), cancellationToken);
            foreignTemplateResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var foreignJob = await other.PostAsync<JsonElement>("/api/kernel/print/render-jobs", Render(item, foreignTemplate.Id), cancellationToken);
            var foreignFinished = await WaitFinishedAsync(other, foreignJob.GetProperty("taskId").GetGuid(), cancellationToken);
            foreignFinished.GetProperty("status").GetString().ShouldBe("failed");
            foreignFinished.GetProperty("hasResultFile").GetBoolean().ShouldBeFalse();
        }),
    ];

    private static string UniqueName() => "模板" + Guid.CreateVersion7().ToString("N")[^12..];

    private static object Render(Guid itemId, Guid templateId) => new { objectCode = ProbeModule.ItemObjectCode, templateId, ids = new[] { itemId } };

    private static object Layout() => new
    {
        version = 2,
        paper = new { size = "custom", widthMm = 60, heightMm = 40, margin = new { top = 2, bottom = 2, left = 2, right = 2 } },
        elements = new object[]
        {
            new { id = "n", type = "text", x = 2, y = 2, width = 36, height = 6, content = "名称：{{name}}" },
            new { id = "q", type = "qrcode", x = 40, y = 2, width = 16, height = 16, content = "{{name}}" },
        },
    };

    private static object Body(string name, long? version = null) => new { version, name, isDefault = true, layout = Layout() };

    private static async Task<(Guid Id, string Name, long Version)> CreateTemplateAsync(TenantClient client, string name, CancellationToken cancellationToken)
    {
        var template = await client.PostAsync<JsonElement>($"{_object}/templates", Body(name), cancellationToken);
        return (template.GetProperty("id").GetGuid(), name, template.GetProperty("version").GetInt64());
    }

    private static async Task<Guid> CreateItemAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var item = await client.PostAsync<JsonElement>("/api/probe/items", new { name = "item-" + Guid.CreateVersion7().ToString("N")[^8..] }, cancellationToken);
        return item.GetProperty("id").GetGuid();
    }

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

            (TimeProvider.System.GetUtcNow() < deadline).ShouldBeTrue("任务在 30 秒内没有结束");
            await Task.Delay(50, cancellationToken);
        }
    }
}
