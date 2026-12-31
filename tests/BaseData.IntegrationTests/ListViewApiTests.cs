using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>列表视图（F-K03，BE-112）：个人视图 / 公共视图的保存、读取、修改、删除与权限。</summary>
public class ListViewApiTests(BaseDataHostFixture fixture)
{
    private const string Views = "/api/kernel/list-views/basedata.material";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RestrictedView_IsListedOnlyForOwnerAndSelectedMembers()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenant, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        using var owner = fixture.CreateClient(tenant, Guid.CreateVersion7());
        using var response = await owner.PostAsJsonAsync("/api/basedata/users", new
        {
            values = new { account = "audience", name = "视图成员", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture) },
        }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var memberId = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
        using var member = fixture.CreateClient(tenant, memberId);
        using var other = fixture.CreateClient(tenant, Guid.CreateVersion7());
        var created = await CreateAsync(owner, new
        {
            scope = "public",
            name = "指定成员",
            columns = new[] { new { key = "name" } },
            settings = new { audienceUserIds = new[] { memberId } },
        });
        (await owner.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Count.ShouldBe(1);
        (await member.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Count.ShouldBe(1);
        (await other.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.ShouldBeEmpty();
        using var denied = await other.DeleteAsync($"{Views}/{created["id"]!.GetValue<Guid>()}", CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PersonalView_Lifecycle_SaveReadUpdateDelete()
    {
        using var client = fixture.CreateClient();

        var created = await CreateAsync(client, ViewBody("scope", "personal", "我的物料"));
        created["scope"]!.GetValue<string>().ShouldBe("personal");
        created["editable"]!.GetValue<bool>().ShouldBeTrue();
        created["columns"]!.AsArray().Select(column => column!["key"]!.GetValue<string>()).ShouldBe(["code", "name"]);
        created["filters"]![0]!["field"]!.GetValue<string>().ShouldBe("materialType");
        created["sort"]![0]!["direction"]!.GetValue<string>().ShouldBe("desc");

        var listed = await client.GetFromJsonAsync<JsonArray>(Views, CancellationToken);
        listed!.Select(view => view!["name"]!.GetValue<string>()).ShouldContain("我的物料");

        var id = created["id"]!.GetValue<Guid>();
        var version = created["version"]!.GetValue<long>();
        using var updated = await client.PutAsJsonAsync($"{Views}/{id}", new { version, name = "我的物料 2", columns = new[] { new { key = "code", width = 120 } } }, CancellationToken);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync(CancellationToken));
        var body = (await updated.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        body["name"]!.GetValue<string>().ShouldBe("我的物料 2");
        body["filters"].ShouldBeNull();
        body["columns"]![0]!["width"]!.GetValue<int>().ShouldBe(120);

        using var stale = await client.PutAsJsonAsync($"{Views}/{id}", new { version, name = "x", columns = new[] { new { key = "code" } } }, CancellationToken);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        using var deleted = await client.DeleteAsync($"{Views}/{id}", CancellationToken);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Select(view => view!["id"]!.GetValue<Guid>()).ShouldNotContain(id);
    }

    [Fact]
    public async Task PersonalView_IsInvisibleToOthers_ButNameMayRepeatAcrossUsers()
    {
        var tenantId = Guid.CreateVersion7();
        using var alice = fixture.CreateClient(tenantId, Guid.CreateVersion7());
        using var bob = fixture.CreateClient(tenantId, Guid.CreateVersion7());
        var mine = await CreateAsync(alice, ViewBody("scope", "personal", "常用"));

        (await bob.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.ShouldBeEmpty();
        using var read = await bob.PutAsJsonAsync($"{Views}/{mine["id"]!.GetValue<Guid>()}", new { version = 1, name = "抢", columns = new[] { new { key = "code" } } }, CancellationToken);
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var delete = await bob.DeleteAsync($"{Views}/{mine["id"]!.GetValue<Guid>()}", CancellationToken);
        delete.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await CreateAsync(bob, ViewBody("scope", "personal", "常用"));

        using var duplicate = await alice.PostAsJsonAsync(Views, ViewBody("scope", "personal", "常用"), CancellationToken);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await duplicate.Content.ReadAsStringAsync(CancellationToken));
        (await duplicate.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("kernel.list_view.name_duplicated");
    }

    [Fact]
    public async Task PublicView_RequiresPublishPermission_AndIsReadableByEveryone()
    {
        var tenantId = Guid.CreateVersion7();
        await fixture.ProvisionTenantAsync(tenantId, "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), CancellationToken);
        using var setup = fixture.CreateClient(tenantId);
        var users = await UserTestApi.ListAsync(setup, CancellationToken);
        var adminId = users!["items"]!.AsArray().Single(user => user!["isTenantAdmin"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
        using var admin = fixture.CreateClient(tenantId, adminId, enforcePermissions: true);
        using var worker = fixture.CreateClient(tenantId, Guid.CreateVersion7(), enforcePermissions: true);

        using var denied = await worker.PostAsJsonAsync(Views, ViewBody("scope", "public", "全员视图"), CancellationToken);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await denied.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("perm.function.denied");

        var published = await CreateAsync(admin, ViewBody("scope", "public", "全员视图"));
        published["editable"]!.GetValue<bool>().ShouldBeTrue();

        var seen = (await worker.GetFromJsonAsync<JsonArray>(Views, CancellationToken))!.Single()!;
        seen["name"]!.GetValue<string>().ShouldBe("全员视图");
        seen["editable"]!.GetValue<bool>().ShouldBeFalse();

        using var edit = await worker.PutAsJsonAsync($"{Views}/{published["id"]!.GetValue<Guid>()}", new { version = published["version"]!.GetValue<long>(), name = "改", columns = new[] { new { key = "code" } } }, CancellationToken);
        edit.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var remove = await worker.DeleteAsync($"{Views}/{published["id"]!.GetValue<Guid>()}", CancellationToken);
        remove.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var removed = await admin.DeleteAsync($"{Views}/{published["id"]!.GetValue<Guid>()}", CancellationToken);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Save_ValidatesAgainstListSchema()
    {
        using var client = fixture.CreateClient();
        using var field = await client.PostAsJsonAsync("/api/kernel/business-objects/basedata.material/fields", new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true }, CancellationToken);
        field.EnsureSuccessStatusCode();

        // 自定义字段可以进视图
        var ok = await CreateAsync(client, new { scope = "personal", name = "含自定义字段", columns = new[] { new { key = "code" }, new { key = "ext.customer_part_no" } }, filters = new[] { new { field = "ext.customer_part_no", @operator = "contains", value = "X" } } });
        ok["columns"]!.AsArray().Count.ShouldBe(2);

        using var response = await client.PostAsJsonAsync(
            Views,
            new
            {
                scope = "personal",
                name = " ",
                columns = new object[] { new { key = "nope" }, new { key = "code" }, new { key = "code" } },
                filters = new object[]
                {
                    new { field = "code", @operator = "gt", value = "1" },
                    new { field = "materialType", @operator = "eq" },
                    new { field = "ext.deleted", @operator = "eq", value = "1" },
                },
                sort = new[] { new { field = "nope", direction = "asc" } },
            },
            CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var text = await response.Content.ReadAsStringAsync(CancellationToken);
        foreach (var path in new[] { "\"name\"", "columns[0].key", "columns[2].key", "filters[0].operator", "filters[1].value", "filters[2].field", "sort[0].field" })
        {
            text.ShouldContain(path);
        }

        using var noScope = await client.PostAsJsonAsync(Views, new { name = "x", columns = new[] { new { key = "code" } } }, CancellationToken);
        noScope.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var noColumns = await client.PostAsJsonAsync(Views, new { scope = "personal", name = "x", columns = Array.Empty<object>() }, CancellationToken);
        noColumns.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Update_CannotChangeScope_AndUnknownObjectIs404()
    {
        using var client = fixture.CreateClient();
        var created = await CreateAsync(client, ViewBody("scope", "personal", "a"));

        using var change = await client.PutAsJsonAsync(
            $"{Views}/{created["id"]!.GetValue<Guid>()}",
            new { version = created["version"]!.GetValue<long>(), scope = "public", name = "a", columns = new[] { new { key = "code" } } },
            CancellationToken);
        change.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var unknown = await client.GetAsync("/api/kernel/list-views/basedata.nothing", CancellationToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static object ViewBody(string key, string scope, string name) => key == "scope"
        ? new
        {
            scope,
            name,
            columns = new[] { new { key = "code" }, new { key = "name" } },
            filters = new[] { new { field = "materialType", @operator = "eq", value = "purchased" } },
            sort = new[] { new { field = "code", direction = "desc" } },
        }
        : throw new ArgumentOutOfRangeException(nameof(key));

    private static async Task<JsonObject> CreateAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync(Views, body, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }
}
