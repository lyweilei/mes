using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Sample.IntegrationTests;

/// <summary>样例单据接口（BE-408）。每个用例用新租户，互不影响。</summary>
public class VoucherApiTests(SampleHostFixture fixture)
{
    private const string Items = "/api/sample/vouchers";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenGet_ReturnsDraftRecord()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, "V-001", "第一张");

        var fetched = await client.GetFromJsonAsync<JsonObject>($"{Items}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        var expected = JsonNode.Parse("""{"code":"V-001","title":"第一张","remark":null,"status":"draft","ext":{}}""");
        JsonNode.DeepEquals(fetched!["values"], expected).ShouldBeTrue(fetched.ToJsonString());
    }

    [Fact]
    public async Task Create_InvalidInput_ReturnsFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = " " } }, CancellationToken);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var fields = problem["errors"]!.AsArray().Select(error => error!["field"]!.GetValue<string>()).ToArray();
        fields.ShouldContain("code");
        fields.ShouldContain("title");
    }

    [Fact]
    public async Task Create_DuplicateCode_ReturnsCodeDuplicated()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "V-DUP", "A");

        using var response = await client.PostAsJsonAsync(Items, new { values = new { code = "V-DUP", title = "B" } }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "common.code.duplicated");
    }

    [Fact]
    public async Task Update_Draft_ChangesFields_StatusAndCodeCannotBeChanged_StaleVersionConflicts()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V-UPD", "A");
        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();

        using var codeChanged = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { code = "V-OTHER", title = "A" } }, CancellationToken);
        using var statusChanged = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { status = "completed" } }, CancellationToken);
        using var updated = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { title = "B", remark = "备注" } }, CancellationToken);
        using var stale = await client.PutAsJsonAsync($"{Items}/{id}", new { version, values = new { title = "C" } }, CancellationToken);

        codeChanged.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        statusChanged.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, "状态只能经状态机流转，不能经修改接口直接改");
        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(CancellationToken));
        var values = (await updated.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["values"]!;
        values["title"]!.GetValue<string>().ShouldBe("B");
        values["status"]!.GetValue<string>().ShouldBe("draft");
        await ReadProblemAsync(stale, HttpStatusCode.Conflict, "common.concurrency.conflict");
    }

    [Fact]
    public async Task Workflow_SubmitThenComplete_UpdatesStatus_AndLocksEditing()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V-FLOW", "A");
        var id = created["id"]!.GetValue<Guid>();

        var actions = await client.GetFromJsonAsync<JsonArray>($"{Items}/{id}/actions", CancellationToken);
        actions!.Select(action => action!["action"]!.GetValue<string>()).Order(StringComparer.Ordinal).ShouldBe(["cancel", "submit"]);

        var submitted = await FireAsync(client, id, "submit", created["version"]!.GetValue<long>());
        submitted["values"]!["status"]!.GetValue<string>().ShouldBe("submitted");

        // 已提交：不能再改、不能删
        using var edit = await client.PutAsJsonAsync($"{Items}/{id}", new { version = submitted["version"]!.GetValue<long>(), values = new { title = "改" } }, CancellationToken);
        using var delete = await client.DeleteAsync($"{Items}/{id}", CancellationToken);
        await ReadProblemAsync(edit, HttpStatusCode.UnprocessableEntity, "sample.voucher.not_editable");
        await ReadProblemAsync(delete, HttpStatusCode.UnprocessableEntity, "sample.voucher.not_editable");

        var completed = await FireAsync(client, id, "complete", submitted["version"]!.GetValue<long>());
        completed["values"]!["status"]!.GetValue<string>().ShouldBe("completed");
    }

    [Fact]
    public async Task Workflow_IllegalTransition_IsRejected()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V-BAD", "A");

        // 草稿不能直接完成
        using var response = await client.PostAsJsonAsync($"{Items}/{created["id"]!.GetValue<Guid>()}/complete", new { version = created["version"]!.GetValue<long>() }, CancellationToken);

        await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity, "kernel.workflow.action_not_allowed");
    }

    [Fact]
    public async Task Workflow_Cancel_FromDraft_ThenNoFurtherActions()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V-CXL", "A");
        var id = created["id"]!.GetValue<Guid>();

        var cancelled = await FireAsync(client, id, "cancel", created["version"]!.GetValue<long>());

        cancelled["values"]!["status"]!.GetValue<string>().ShouldBe("cancelled");
        (await client.GetFromJsonAsync<JsonArray>($"{Items}/{id}/actions", CancellationToken))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task Lifecycle_IsRecordedInAuditLog_WithStatusTransition()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, "V-AUDIT", "A");
        var id = created["id"]!.GetValue<Guid>();
        await FireAsync(client, id, "submit", created["version"]!.GetValue<long>());

        var history = await client.GetFromJsonAsync<JsonObject>($"/api/kernel/audit-logs/records/sample.voucher/{id}", CancellationToken);

        var items = history!["items"]!.AsArray();
        items.Select(item => item!["action"]!.GetValue<string>()).ShouldBe(["update", "create"]); // 时间倒序
        var status = items[0]!["changes"]!.AsArray().Single(change => change!["field"]!.GetValue<string>() == "status")!;
        status["old"]!.GetValue<string>().ShouldBe("draft");
        status["new"]!.GetValue<string>().ShouldBe("submitted");
    }

    [Fact]
    public async Task Delete_Draft_RemovesItem_ThenGetReturnsNotFound()
    {
        using var client = fixture.CreateClient();
        var id = (await CreateAsync(client, "V-DEL", "A"))["id"]!.GetValue<Guid>();

        using var deleted = await client.DeleteAsync($"{Items}/{id}", CancellationToken);
        using var fetched = await client.GetAsync($"{Items}/{id}", CancellationToken);

        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        fetched.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Query_FiltersByStatus()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "V-Q1", "A");
        var second = await CreateAsync(client, "V-Q2", "B");
        await FireAsync(client, second["id"]!.GetValue<Guid>(), "submit", second["version"]!.GetValue<long>());

        using var response = await client.PostAsJsonAsync($"{Items}/query", new { filters = new[] { new { field = "status", @operator = "eq", value = "submitted" } } }, CancellationToken);

        var list = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        list["items"]!.AsArray().Select(row => row!["values"]!["code"]!.GetValue<string>()).ShouldBe(["V-Q2"]);
    }

    [Fact]
    public async Task Export_ReturnsWorkbook()
    {
        using var client = fixture.CreateClient();
        await CreateAsync(client, "V-EXP", "A");

        using var response = await client.PostAsJsonAsync($"{Items}/export", new { }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync(CancellationToken)).Length.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Schemas_AreProvidedByKernel_WithoutModuleCode()
    {
        using var client = fixture.CreateClient();

        using var form = await client.GetAsync("/api/kernel/form-schemas/sample.voucher?mode=create", CancellationToken);
        using var list = await client.GetAsync("/api/kernel/list-schemas/sample.voucher", CancellationToken);

        form.StatusCode.ShouldBe(HttpStatusCode.OK, await form.Content.ReadAsStringAsync(CancellationToken));
        list.StatusCode.ShouldBe(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<JsonObject> FireAsync(HttpClient client, Guid id, string action, long version)
    {
        using var response = await client.PostAsJsonAsync($"{Items}/{id}/{action}", new { version }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> CreateAsync(HttpClient client, string code, string title)
    {
        using var response = await client.PostAsJsonAsync(Items, new { values = new { code, title } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(status, body);
        var problem = JsonNode.Parse(body).ShouldBeOfType<JsonObject>();
        problem["code"]!.GetValue<string>().ShouldBe(code, body);
        return problem;
    }
}
