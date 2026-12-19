using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace BaseData.IntegrationTests;

/// <summary>操作日志（F-K10，BE-108）：统一拦截器记录业务数据变更前后值、权限 / 配置 / 导出留痕、日志不可改删。</summary>
public class AuditLogApiTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Logs = "/api/kernel/audit-logs";
    private const string Roles = "/api/kernel/roles";
    private const string Fields = "/api/kernel/business-objects/basedata.material/fields";

    private static readonly string[] _viewOnly = ["basedata.material.view"];
    private static readonly string[] _viewAndCreate = ["basedata.material.view", "basedata.material.create"];
    private static readonly string[] _forbiddenStatements = ["UPDATE kernel.audit_log SET action = 'x'", "DELETE FROM kernel.audit_log", "TRUNCATE kernel.audit_log"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MaterialLifecycle_IsRecordedWithBeforeAndAfterValues()
    {
        var userId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(userId: userId);
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        using var field = await client.PostAsJsonAsync(Fields, new { code = "customer_part_no", type = "text", name = "客户料号" }, CancellationToken);
        field.EnsureSuccessStatusCode();
        var created = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-AUDIT", name = "支架", materialType = "self_made", uomId = uom, ext = new { customer_part_no = "A-1" } } });
        var id = created["id"]!.GetValue<Guid>();
        var updated = await SaveAsync(
            client, HttpMethod.Put, $"{Materials}/{id}",
            new { version = created["version"], values = new { name = "支架（新）", ext = new { customer_part_no = "B-2" } } });
        var enabled = await MaterialTestData.FireAsync(client, id, "enable", CancellationToken);
        enabled["values"]!["status"]!.GetValue<string>().ShouldBe("active");
        using var deleted = await client.DeleteAsync($"{Materials}/{id}", CancellationToken);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        updated["values"]!["name"]!.GetValue<string>().ShouldBe("支架（新）");

        var history = await client.GetFromJsonAsync<JsonObject>($"{Logs}/records/basedata.material/{id}", CancellationToken);

        var items = history!["items"]!.AsArray();
        items.Select(item => item!["action"]!.GetValue<string>()).ShouldBe(["delete", "update", "update", "create"]); // 时间倒序：删除、启用（状态流转）、改名、创建
        items.ShouldAllBe(item => item!["userId"]!.GetValue<Guid>() == userId && item["recordLabel"]!.GetValue<string>() == "M-AUDIT" && item["category"]!.GetValue<string>() == "data");

        // 状态流转（启用）也记入操作日志：只有状态一个字段变化
        var transition = items[1]!["changes"]!.AsArray().ToDictionary(change => change!["field"]!.GetValue<string>(), change => change!);
        transition.Keys.ShouldBe(["status"]);
        transition["status"]["old"]!.GetValue<string>().ShouldBe("draft");
        transition["status"]["new"]!.GetValue<string>().ShouldBe("active");

        var update = items[2]!["changes"]!.AsArray().ToDictionary(change => change!["field"]!.GetValue<string>(), change => change!);
        update.Keys.Order().ShouldBe(["ext.customer_part_no", "name"]);
        update["name"]["old"]!.GetValue<string>().ShouldBe("支架");
        update["name"]["new"]!.GetValue<string>().ShouldBe("支架（新）");
        update["ext.customer_part_no"]["old"]!.GetValue<string>().ShouldBe("A-1");
        update["ext.customer_part_no"]["new"]!.GetValue<string>().ShouldBe("B-2");

        var create = items[3]!["changes"]!.AsArray().ToDictionary(change => change!["field"]!.GetValue<string>(), change => change!);
        create["code"]["old"].ShouldBeNull();
        create["code"]["new"]!.GetValue<string>().ShouldBe("M-AUDIT");
        create.ShouldContainKey("uomId");

        var removal = items[0]!["changes"]!.AsArray().ToDictionary(change => change!["field"]!.GetValue<string>(), change => change!);
        removal["code"]["old"]!.GetValue<string>().ShouldBe("M-AUDIT");
        removal["code"]["new"].ShouldBeNull();
    }

    [Fact]
    public async Task Update_WithoutRealChanges_WritesNoLog()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var created = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-NOOP", name = "a", materialType = "self_made", uomId = uom } });
        var id = created["id"]!.GetValue<Guid>();

        await SaveAsync(client, HttpMethod.Put, $"{Materials}/{id}", new { version = created["version"], values = new { name = "a" } });

        var history = await client.GetFromJsonAsync<JsonObject>($"{Logs}/records/basedata.material/{id}", CancellationToken);
        history!["items"]!.AsArray().Select(item => item!["action"]!.GetValue<string>()).ShouldBe(["create"]);
    }

    [Fact]
    public async Task GlobalSearch_FiltersByCategoryActionObjectAndKeyword_AndPages()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        var first = await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-A1", name = "a", materialType = "self_made", uomId = uom } });
        await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-B2", name = "b", materialType = "self_made", uomId = uom } });
        using var removed = await client.DeleteAsync($"{Materials}/{first["id"]}", CancellationToken);
        removed.EnsureSuccessStatusCode();
        using var field = await client.PostAsJsonAsync(Fields, new { code = "remark2", type = "text", name = "备注二" }, CancellationToken);
        field.EnsureSuccessStatusCode();

        var deletes = await client.GetFromJsonAsync<JsonObject>($"{Logs}?action=delete&objectCode=basedata.material", CancellationToken);
        deletes!["items"]!.AsArray().Select(item => item!["recordLabel"]!.GetValue<string>()).ShouldBe(["M-A1"]);
        deletes["total"]!.GetValue<long>().ShouldBe(1);

        var config = await client.GetFromJsonAsync<JsonObject>($"{Logs}?category=config", CancellationToken);
        config!["items"]!.AsArray().ShouldHaveSingleItem()!["recordLabel"]!.GetValue<string>().ShouldBe("remark2");

        var keyword = await client.GetFromJsonAsync<JsonObject>($"{Logs}?keyword=b2", CancellationToken);
        keyword!["items"]!.AsArray().ShouldHaveSingleItem()!["recordLabel"]!.GetValue<string>().ShouldBe("M-B2");

        var paged = await client.GetFromJsonAsync<JsonObject>($"{Logs}?category=data&objectCode=basedata.material&pageSize=2&page=2", CancellationToken);
        paged!["total"]!.GetValue<long>().ShouldBe(3); // M-A1 新增 + 删除，M-B2 新增
        paged["items"]!.AsArray().Count.ShouldBe(1);

        var future = await client.GetFromJsonAsync<JsonObject>($"{Logs}?from={Uri.EscapeDataString(TimeProvider.System.GetUtcNow().AddDays(1).ToString("O"))}", CancellationToken);
        future!["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task GlobalSearch_InvalidFilter_ReturnsValidationError()
    {
        using var client = fixture.CreateClient();

        using var response = await client.GetAsync($"{Logs}?category=nope", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RoleChanges_AreRecordedAsPermissionLogs()
    {
        using var client = fixture.CreateClient();
        var created = await SaveAsync(client, HttpMethod.Post, Roles, new { name = "物料员", defaultScope = "self", permissions = _viewOnly });
        var id = created["id"]!.GetValue<Guid>();
        await SaveAsync(
            client, HttpMethod.Put, $"{Roles}/{id}",
            new { name = "物料员", defaultScope = "self", permissions = _viewAndCreate, version = created["version"] });

        var history = await client.GetFromJsonAsync<JsonObject>($"{Logs}?category=permission", CancellationToken);

        var items = history!["items"]!.AsArray();
        items.Select(item => item!["action"]!.GetValue<string>()).ShouldBe(["update", "create"]);
        var change = items[0]!["changes"]!.AsArray().ShouldHaveSingleItem()!;
        change["field"]!.GetValue<string>().ShouldBe("permissions");
        change["old"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["basedata.material.view"]);
        change["new"]!.AsArray().Select(item => item!.GetValue<string>()).ShouldBe(["basedata.material.create", "basedata.material.view"]);
        items[0]!["objectCode"]!.GetValue<string>().ShouldBe("kernel.role");
        items[0]!["recordLabel"]!.GetValue<string>().ShouldBe("物料员");
    }

    [Fact]
    public async Task Export_IsRecorded()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PostAsJsonAsync(Materials + "/export", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));

        var logs = await client.GetFromJsonAsync<JsonObject>($"{Logs}?category=import_export", CancellationToken);
        var item = logs!["items"]!.AsArray().ShouldHaveSingleItem()!;
        item["action"]!.GetValue<string>().ShouldBe("export");
        item["objectCode"]!.GetValue<string>().ShouldBe("basedata.material");
        item["detail"]!.GetValue<string>().ShouldContain("rows=0");
    }

    [Fact]
    public async Task Logs_OfAnotherTenant_AreNotVisible()
    {
        using var owner = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(owner, CancellationToken);
        var created = await SaveAsync(owner, HttpMethod.Post, Materials, new { values = new { code = "M-OWN", name = "a", materialType = "self_made", uomId = uom } });
        using var other = fixture.CreateClient();

        var global = await other.GetFromJsonAsync<JsonObject>(Logs, CancellationToken);
        var history = await other.GetFromJsonAsync<JsonObject>($"{Logs}/records/basedata.material/{created["id"]}", CancellationToken);

        global!["items"]!.AsArray().ShouldBeEmpty();
        history!["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task ViewingLogs_RequiresAuditPermission()
    {
        var tenantId = Guid.CreateVersion7();
        using var setup = fixture.CreateClient(tenantId);
        using var limited = fixture.CreateClient(tenantId, Guid.CreateVersion7(), enforcePermissions: true);

        using var response = await limited.GetAsync(Logs, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Database_RejectsUpdateDeleteAndTruncate_EvenForOwnerAndSuperuser()
    {
        using var client = fixture.CreateClient();
        var uom = await MaterialTestData.UnitAsync(client, CancellationToken);
        await SaveAsync(client, HttpMethod.Post, Materials, new { values = new { code = "M-IMM", name = "a", materialType = "self_made", uomId = uom } });

        foreach (var statement in _forbiddenStatements)
        {
            await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
            await connection.OpenAsync(CancellationToken);
            await using var command = new NpgsqlCommand(statement, connection);
            var exception = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(CancellationToken));
            exception.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
        }

        await using var app = new NpgsqlConnection(fixture.Database.AppConnectionString);
        await app.OpenAsync(CancellationToken);
        await using var appCommand = new NpgsqlCommand("DELETE FROM kernel.audit_log", app);
        (await Should.ThrowAsync<PostgresException>(() => appCommand.ExecuteNonQueryAsync(CancellationToken))).SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    private static async Task<JsonObject> SaveAsync(HttpClient client, HttpMethod method, string url, object body)
    {
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request, CancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }
}
