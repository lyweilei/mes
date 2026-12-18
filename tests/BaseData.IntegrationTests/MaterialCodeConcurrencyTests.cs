using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// 编码并发测试（QA-102）：经真实接口、多个用户同时新建物料，自动编码不重号、手工编码只有一个成功。
/// 内核层的取号并发（<c>NumberingApiTests</c>）只证明取号服务本身；这里验证整条保存链路（取号 → 保存 → 唯一索引）。
/// </summary>
public class MaterialCodeConcurrencyTests(BaseDataHostFixture fixture)
{
    private const string Materials = "/api/basedata/materials";
    private const string Categories = "/api/basedata/material-categories";
    private const string Rule = "/api/kernel/numbering/objects/basedata.material/rule";

    private static readonly object[] _categorySerial =
    [
        new { kind = "category", categoryKey = "category" },
        new { kind = "serial", length = 4, reset = "never" },
    ];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>PRD 验收：两人同时新建同分类物料，编码不重号；不同分类各自从 1 起计数。</summary>
    [Fact]
    public async Task TwoUsersCreatingMaterialsInTheSameCategory_NeverGetTheSameCode()
    {
        var tenantId = Guid.CreateVersion7();
        using var setup = fixture.CreateClient(tenantId);
        await UseAutoRuleAsync(setup);
        var categoryA = await CreateCategoryAsync(setup, "A");
        var categoryB = await CreateCategoryAsync(setup, "B");
        var unit = await MaterialTestData.UnitAsync(setup, CancellationToken);
        using var alice = fixture.CreateClient(tenantId);
        using var bob = fixture.CreateClient(tenantId);

        const int PerUser = 20;
        var requests = Enumerable.Range(0, PerUser).SelectMany(index => new[]
        {
            CreateAsync(alice, unit, index % 2 == 0 ? categoryA : categoryB),
            CreateAsync(bob, unit, index % 2 == 0 ? categoryA : categoryB),
        });
        var results = await Task.WhenAll(requests);

        results.ShouldAllBe(result => result.Status == HttpStatusCode.Created, string.Join(Environment.NewLine, results.Where(r => r.Status != HttpStatusCode.Created).Select(r => r.Body)));
        var codes = results.Select(result => result.Code!).ToList();
        codes.Distinct().Count().ShouldBe(codes.Count, "出现了重号：" + string.Join(", ", codes.GroupBy(code => code).Where(group => group.Count() > 1).Select(group => group.Key)));
        codes.Where(code => code.StartsWith('A')).Order().ShouldBe(Enumerable.Range(1, PerUser).Select(number => $"A{number:0000}"));
        codes.Where(code => code.StartsWith('B')).Order().ShouldBe(Enumerable.Range(1, PerUser).Select(number => $"B{number:0000}"));

        // 落库的编码同样唯一，没有被唯一索引吞掉的情况
        (await StoredCountAsync(setup)).ShouldBe(codes.Count);
    }

    [Fact]
    public async Task ConcurrentCreation_AfterAnEarlierBatch_ContinuesTheSequenceWithoutReusingNumbers()
    {
        var tenantId = Guid.CreateVersion7();
        using var setup = fixture.CreateClient(tenantId);
        await UseAutoRuleAsync(setup);
        var category = await CreateCategoryAsync(setup, "C");
        var unit = await MaterialTestData.UnitAsync(setup, CancellationToken);

        var first = await CreateAsync(setup, unit, category);
        first.Code.ShouldBe("C0001");

        using var alice = fixture.CreateClient(tenantId);
        using var bob = fixture.CreateClient(tenantId);
        var results = await Task.WhenAll(Enumerable.Range(0, 10).SelectMany(_ => new[] { CreateAsync(alice, unit, category), CreateAsync(bob, unit, category) }));

        results.Select(result => result.Code!).Order().ShouldBe(Enumerable.Range(2, 20).Select(number => $"C{number:0000}"));
    }

    [Fact]
    public async Task TwoTenantsCreatingInTheSameCategoryAtOnce_CountIndependently()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        using var setupA = fixture.CreateClient(tenantA);
        using var setupB = fixture.CreateClient(tenantB);
        foreach (var setup in new[] { setupA, setupB })
        {
            await UseAutoRuleAsync(setup);
        }

        var categoryA = await CreateCategoryAsync(setupA, "A");
        var categoryB = await CreateCategoryAsync(setupB, "A");
        var unitA = await MaterialTestData.UnitAsync(setupA, CancellationToken);
        var unitB = await MaterialTestData.UnitAsync(setupB, CancellationToken);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).SelectMany(_ => new[] { CreateAsync(setupA, unitA, categoryA), CreateAsync(setupB, unitB, categoryB) }));

        results.Select(result => result.Code!).GroupBy(code => code).ShouldAllBe(group => group.Count() == 2, "两个租户应各自从 A0001 起，互不占号");
    }

    [Fact]
    public async Task ConcurrentManualCodes_OnlyOneCreationWins_AndTheRestAreRejectedAsDuplicates()
    {
        var tenantId = Guid.CreateVersion7();
        using var setup = fixture.CreateClient(tenantId);
        var unit = await MaterialTestData.UnitAsync(setup, CancellationToken);
        using var alice = fixture.CreateClient(tenantId);
        using var bob = fixture.CreateClient(tenantId);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).SelectMany(_ => new[] { CreateAsync(alice, unit, null, "M-SAME"), CreateAsync(bob, unit, null, "M-SAME") }));

        results.Count(result => result.Status == HttpStatusCode.Created).ShouldBe(1, string.Join(Environment.NewLine, results.Select(r => $"{(int)r.Status} {r.Body}")));
        results.Where(result => result.Status != HttpStatusCode.Created).ShouldAllBe(result => result.Status == HttpStatusCode.UnprocessableEntity && result.Body.Contains("common.code.duplicated", StringComparison.Ordinal));
        (await StoredCountAsync(setup)).ShouldBe(1);
    }

    private static async Task<int> StoredCountAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(Materials + "/query", new { page = 1, pageSize = 100 }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (int)(await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["total"]!.GetValue<long>();
    }

    private static async Task UseAutoRuleAsync(HttpClient client)
    {
        using var response = await client.PutAsJsonAsync(Rule, new { mode = "auto", segments = _categorySerial }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<Guid> CreateCategoryAsync(HttpClient client, string code)
    {
        using var response = await client.PostAsJsonAsync(Categories, new { values = new { code, name = code } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    /// <summary>新建物料；自动编码时不传编码，手工编码传 <paramref name="code"/>。</summary>
    private static async Task<(HttpStatusCode Status, string? Code, string Body)> CreateAsync(HttpClient client, Guid unit, Guid? category, string? code = null)
    {
        using var response = await client.PostAsJsonAsync(
            Materials,
            new { values = new { code, name = "并发物料", materialType = "self_made", uomId = unit, categoryId = category } },
            CancellationToken);
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        var created = response.StatusCode == HttpStatusCode.Created ? JsonNode.Parse(body)!["values"]!["code"]!.GetValue<string>() : null;
        return (response.StatusCode, created, body);
    }
}
