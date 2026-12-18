using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Numbering;

namespace BaseData.IntegrationTests;

/// <summary>编码规则（F-K04，BE-107）：规则配置、预览、并发取号、按分类 / 周期独立计数、规则修改只影响之后、权限。</summary>
public class NumberingApiTests(BaseDataHostFixture fixture)
{
    private const string Material = "basedata.material";
    private const string Objects = "/api/kernel/numbering/objects";

    private static readonly string[] _numberingView = ["kernel.numbering.view"];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static object[] CategorySerial(int length = 4, string reset = "never", string prefix = "") =>
    [
        .. prefix.Length > 0 ? new object[] { new { kind = "prefix", text = prefix } } : [],
        new { kind = "category", categoryKey = "category" },
        new { kind = "serial", length, reset },
    ];

    private static NumberingContext Category(string value, DateOnly? date = null) =>
        new() { Categories = new Dictionary<string, string> { ["category"] = value }, Date = date };

    private static async Task<HttpResponseMessage> SaveRuleAsync(HttpClient client, string mode, object[] segments, long? version = null) =>
        await client.PutAsJsonAsync($"{Objects}/{Material}/rule", new { mode, segments, version }, CancellationToken);

    private Task<T> InTenantAsync<T>(Guid tenant, Func<INumberingService, Task<T>> action) =>
        fixture.InTenantAsync(tenant, provider => action(provider.GetRequiredService<INumberingService>()));

    [Fact]
    public async Task List_WithoutConfiguration_ShowsDefaultManualRule()
    {
        using var client = fixture.CreateClient();

        var list = await client.GetFromJsonAsync<JsonArray>(Objects, CancellationToken);

        var material = list.ShouldNotBeNull().Single(item => item!["objectCode"]!.GetValue<string>() == Material)!;
        material["mode"]!.GetValue<string>().ShouldBe("manual");
        material["isConfigured"]!.GetValue<bool>().ShouldBeFalse();
        material["categoryKeys"]!.AsArray().Select(key => key!.GetValue<string>()).ShouldBe(["category"]);
        material["nameKey"]!.GetValue<string>().ShouldBe("numbering.basedata.material");
    }

    [Fact]
    public async Task Save_ThenGet_RoundTripsAndRequiresVersionOnUpdate()
    {
        using var client = fixture.CreateClient();

        using var first = await SaveRuleAsync(client, "auto", CategorySerial(prefix: "MAT"));
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var saved = (await first.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        saved["isConfigured"]!.GetValue<bool>().ShouldBeTrue();
        saved["segments"]!.AsArray().Count.ShouldBe(3);
        var version = saved["version"]!.GetValue<long>();

        using var noVersion = await SaveRuleAsync(client, "auto", CategorySerial());
        noVersion.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var stale = await SaveRuleAsync(client, "auto", CategorySerial(), version + 12345);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        using var updated = await SaveRuleAsync(client, "auto_editable", CategorySerial(5), version);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var got = await client.GetFromJsonAsync<JsonObject>($"{Objects}/{Material}", CancellationToken);
        got!["mode"]!.GetValue<string>().ShouldBe("auto_editable");
        got["segments"]!.AsArray()[1]!["length"]!.GetValue<int>().ShouldBe(5);
    }

    [Fact]
    public async Task Save_InvalidRule_ReturnsFieldErrors()
    {
        using var client = fixture.CreateClient();

        using var response = await SaveRuleAsync(client, "weird", [new { kind = "category", categoryKey = "nope" }, new { kind = "serial", length = 0 }]);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        body.ShouldContain("mode");
        body.ShouldContain("segments[0].categoryKey");
        body.ShouldContain("segments[1].length");
    }

    [Fact]
    public async Task Save_UnknownObject_Returns404()
    {
        using var client = fixture.CreateClient();

        using var response = await client.PutAsJsonAsync($"{Objects}/no.such_object/rule", new { mode = "auto", segments = CategorySerial() }, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Preview_UsesDraftRule_AndDoesNotConsumeNumbers()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        using var saved = await SaveRuleAsync(client, "auto", CategorySerial(prefix: "M"));
        saved.EnsureSuccessStatusCode();

        string? preview = null;
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.PostAsJsonAsync($"{Objects}/{Material}/preview", new { segments = CategorySerial(prefix: "M"), categories = new { category = "A1" } }, CancellationToken);
            response.EnsureSuccessStatusCode();
            preview = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["code"]!.GetValue<string>();
            preview.ShouldBe("MA10001", "预览不占号，两次预览相同");
        }

        (await InTenantAsync(tenant, service => service.NextAsync(Material, Category("A1"), CancellationToken))).Value.ShouldBe(preview);
        using var after = await client.PostAsJsonAsync($"{Objects}/{Material}/preview", new { segments = CategorySerial(prefix: "M"), categories = new { category = "A1" } }, CancellationToken);
        (await after.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["code"]!.GetValue<string>().ShouldBe("MA10002");

        using var missing = await client.PostAsJsonAsync($"{Objects}/{Material}/preview", new { segments = CategorySerial() }, CancellationToken);
        missing.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    /// <summary>PRD 验收：「分类编码 + 4 位流水，按分类独立计数」，并发新建同分类物料不重号。</summary>
    [Fact]
    public async Task ConcurrentNext_SameCategory_NeverDuplicates_AndCategoriesCountIndependently()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        (await SaveRuleAsync(client, "auto", CategorySerial())).EnsureSuccessStatusCode();

        var tasks = Enumerable.Range(0, 40).Select(index =>
            InTenantAsync(tenant, service => service.NextAsync(Material, Category(index % 2 == 0 ? "A" : "B"), CancellationToken)));
        var codes = (await Task.WhenAll(tasks)).Select(result => result.Value).ToList();

        codes.Distinct().Count().ShouldBe(40);
        codes.Where(code => code.StartsWith('A')).Order().ShouldBe(Enumerable.Range(1, 20).Select(number => $"A{number:0000}"));
        codes.Where(code => code.StartsWith('B')).Order().ShouldBe(Enumerable.Range(1, 20).Select(number => $"B{number:0000}"));
    }

    [Fact]
    public async Task Counters_AreIndependentPerTenant()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        foreach (var tenant in new[] { tenantA, tenantB })
        {
            using var client = fixture.CreateClient(tenant);
            (await SaveRuleAsync(client, "auto", CategorySerial())).EnsureSuccessStatusCode();
        }

        (await InTenantAsync(tenantA, service => service.NextAsync(Material, Category("X"), CancellationToken))).Value.ShouldBe("X0001");
        (await InTenantAsync(tenantA, service => service.NextAsync(Material, Category("X"), CancellationToken))).Value.ShouldBe("X0002");
        (await InTenantAsync(tenantB, service => service.NextAsync(Material, Category("X"), CancellationToken))).Value.ShouldBe("X0001");
    }

    [Fact]
    public async Task DailyReset_RestartsEachDay_AndOtherPeriodsKeepCounting()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        (await SaveRuleAsync(client, "auto", [new { kind = "date", dateFormat = "year_month_day" }, new { kind = "serial", length = 3, reset = "daily" }])).EnsureSuccessStatusCode();
        var monday = new DateOnly(2026, 12, 7);

        (await InTenantAsync(tenant, service => service.NextAsync(Material, new NumberingContext { Date = monday }, CancellationToken))).Value.ShouldBe("20261207001");
        (await InTenantAsync(tenant, service => service.NextAsync(Material, new NumberingContext { Date = monday }, CancellationToken))).Value.ShouldBe("20261207002");
        (await InTenantAsync(tenant, service => service.NextAsync(Material, new NumberingContext { Date = monday.AddDays(1) }, CancellationToken))).Value.ShouldBe("20261208001");
    }

    [Fact]
    public async Task NextBatch_AllocatesContiguousBlock_ThenNextContinues()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        (await SaveRuleAsync(client, "auto", [new { kind = "prefix", text = "IMP" }, new { kind = "serial", length = 4, start = 100 }])).EnsureSuccessStatusCode();

        var batch = await InTenantAsync(tenant, service => service.NextBatchAsync(Material, 3, null, CancellationToken));
        var next = await InTenantAsync(tenant, service => service.NextAsync(Material, null, CancellationToken));

        batch.Value.ShouldBe(["IMP0100", "IMP0101", "IMP0102"]);
        next.Value.ShouldBe("IMP0103");
    }

    [Fact]
    public async Task RuleChange_OnlyAffectsLaterNumbers_AndOldNumbersAreNeverReissued()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        using var first = await SaveRuleAsync(client, "auto", CategorySerial(prefix: "OLD"));
        var version = (await first.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();
        (await InTenantAsync(tenant, service => service.NextAsync(Material, Category("A"), CancellationToken))).Value.ShouldBe("OLDA0001");

        (await SaveRuleAsync(client, "auto", CategorySerial(prefix: "NEW"), version)).EnsureSuccessStatusCode();
        (await InTenantAsync(tenant, service => service.NextAsync(Material, Category("A"), CancellationToken))).Value.ShouldBe("NEWA0001");

        // 改回旧前缀：旧计数器还在，不会重发 OLDA0001
        var current = await client.GetFromJsonAsync<JsonObject>($"{Objects}/{Material}", CancellationToken);
        (await SaveRuleAsync(client, "auto", CategorySerial(prefix: "OLD"), current!["version"]!.GetValue<long>())).EnsureSuccessStatusCode();
        (await InTenantAsync(tenant, service => service.NextAsync(Material, Category("A"), CancellationToken))).Value.ShouldBe("OLDA0002");
    }

    [Fact]
    public async Task SerialExhausted_FailsInsteadOfWrappingAround()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        (await SaveRuleAsync(client, "auto", [new { kind = "serial", length = 1 }])).EnsureSuccessStatusCode();

        for (var number = 1; number <= 9; number++)
        {
            (await InTenantAsync(tenant, service => service.NextAsync(Material, null, CancellationToken))).Value.ShouldBe(number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var result = await InTenantAsync(tenant, service => service.NextAsync(Material, null, CancellationToken));
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(NumberingErrors.SerialExhausted);
    }

    [Fact]
    public async Task NextWithoutRule_FailsWithRuleMissing_AndMissingCategoryFails()
    {
        var tenant = Guid.CreateVersion7();

        (await InTenantAsync(tenant, service => service.NextAsync(Material, null, CancellationToken))).Error.Code.ShouldBe(NumberingErrors.RuleMissing);

        using var client = fixture.CreateClient(tenant);
        (await SaveRuleAsync(client, "auto", CategorySerial())).EnsureSuccessStatusCode();
        (await InTenantAsync(tenant, service => service.NextAsync(Material, null, CancellationToken))).Error.Code.ShouldBe(NumberingErrors.CategoryRequired);
    }

    [Fact]
    public async Task ResolveCode_FollowsMode()
    {
        var tenant = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenant);
        var context = Category("A");

        // 默认手工
        (await InTenantAsync(tenant, service => service.ResolveCodeAsync(Material, null, context, CancellationToken))).Error.Code.ShouldBe(NumberingErrors.CodeRequired);
        (await InTenantAsync(tenant, service => service.ResolveCodeAsync(Material, " MY-1 ", context, CancellationToken))).Value.ShouldBe("MY-1");

        using var auto = await SaveRuleAsync(client, "auto", CategorySerial());
        var version = (await auto.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();
        (await InTenantAsync(tenant, service => service.ResolveCodeAsync(Material, "IGNORED", context, CancellationToken))).Value.ShouldBe("A0001");

        (await SaveRuleAsync(client, "auto_editable", CategorySerial(), version)).EnsureSuccessStatusCode();
        (await InTenantAsync(tenant, service => service.ResolveCodeAsync(Material, "HAND", context, CancellationToken))).Value.ShouldBe("HAND");
        (await InTenantAsync(tenant, service => service.ResolveCodeAsync(Material, null, context, CancellationToken))).Value.ShouldBe("A0002");
    }

    [Fact]
    public async Task Permissions_ViewAllowsRead_ManageRequiredToSave()
    {
        var tenant = Guid.CreateVersion7();
        using var admin = fixture.CreateClient(tenant);
        using var created = await admin.PostAsJsonAsync("/api/basedata/users", new { values = new { account = "viewer", name = "viewer", phone = "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture), departmentIds = Array.Empty<Guid>() } }, CancellationToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(CancellationToken));
        var user = (await created.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();

        using var viewer = fixture.CreateClient(tenant, user, enforcePermissions: true);
        (await viewer.GetAsync(new Uri(Objects, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var roleResponse = await admin.PostAsJsonAsync("/api/kernel/roles", new { name = "编码查看", defaultScope = "self", permissions = _numberingView }, CancellationToken);
        roleResponse.EnsureSuccessStatusCode();
        var role = (await roleResponse.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
        using var members = await admin.PutAsJsonAsync($"/api/kernel/roles/{role["id"]}/users", new { userIds = new[] { user }, version = role["version"] }, CancellationToken);
        members.EnsureSuccessStatusCode();

        (await viewer.GetAsync(new Uri(Objects, UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var preview = await viewer.PostAsJsonAsync($"{Objects}/{Material}/preview", new { segments = CategorySerial(), categories = new { category = "A" } }, CancellationToken);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var save = await SaveRuleAsync(viewer, "auto", CategorySerial());
        save.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
