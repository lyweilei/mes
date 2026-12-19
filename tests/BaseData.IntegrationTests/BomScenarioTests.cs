using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// BOM 场景测试（QA-202）：多级展开的性能与结构、循环引用被拒并指出路径、版本切换对展开结果的影响。
/// 单个接口的字段与错误码用例见 <see cref="BomApiTests"/>，环检测算法本身见 <c>BaseData.UnitTests/BomCycleDetectorTests</c>。
/// </summary>
public class BomScenarioTests(BaseDataHostFixture fixture)
{
    private const string Boms = "/api/basedata/boms";
    private const string Materials = "/api/basedata/materials";
    private const int ExpandBudgetMilliseconds = 2000;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // —— 多级展开性能 ——

    [Fact]
    public async Task Expand_FiveLevelsWithMoreThan500Nodes_FinishesWithinTwoSeconds()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        const int Width = 5;
        const int FanOut = 3;

        // 5 级：根 → 第 1 层 5 个部件 → 每个部件用下一层 3 个部件（层内共用）→ … → 第 4 层部件用 3 种外购件。
        // 展开节点数 = 5 + 15 + 45 + 135 + 405 = 605（同一部件在不同分支重复展开）
        var root = await MaterialAsync(client, unit, "ROOT", "self_made");
        var layers = new List<Guid[]>();
        for (var level = 1; level <= 4; level++)
        {
            var layer = new Guid[Width];
            for (var j = 0; j < Width; j++)
            {
                layer[j] = await MaterialAsync(client, unit, $"L{level}-{j}", "self_made");
            }

            layers.Add(layer);
        }

        var leaves = new[] { await MaterialAsync(client, unit, "LEAF-0", "purchased"), await MaterialAsync(client, unit, "LEAF-1", "purchased"), await MaterialAsync(client, unit, "LEAF-2", "purchased") };
        for (var level = 3; level >= 0; level--)
        {
            for (var j = 0; j < Width; j++)
            {
                var children = level == 3
                    ? leaves
                    : [.. Enumerable.Range(0, FanOut).Select(k => layers[level + 1][(j + k) % Width])];
                var parent = layers[level][j];
                await SubmitAsync(client, await CreateBomAsync(client, parent, children.Select(child => Line(child, "1"))));
            }
        }

        var top = await CreateBomAsync(client, root, layers[0].Select(child => Line(child, "1")));
        await SubmitAsync(client, top);

        // 预热一次（JIT、连接池、计划缓存），再取三次计时，每次都必须在预算内
        await ExpandAsync(client, top);
        var elapsed = new List<long>();
        JsonObject? expanded = null;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            expanded = await ExpandAsync(client, top);
            watch.Stop();
            elapsed.Add(watch.ElapsedMilliseconds);
        }

        var nodes = expanded!["nodes"]!.AsArray();
        nodes.Count.ShouldBe(605);
        nodes.Max(node => node!["level"]!.GetValue<int>()).ShouldBe(5);
        nodes.Count(node => node!["level"]!.GetValue<int>() == 5).ShouldBe(405);
        nodes.Any(node => node!["truncated"]!.GetValue<bool>()).ShouldBeFalse("5 级在默认层级内，不应被截断");
        nodes.Where(node => node!["level"]!.GetValue<int>() == 5).ShouldAllBe(node => node!["cumulativeQty"]!.GetValue<string>() == "1");
        elapsed.ShouldAllBe(milliseconds => milliseconds < ExpandBudgetMilliseconds, $"展开 605 个节点耗时（毫秒）：{string.Join(", ", elapsed)}");
    }

    // —— 循环引用 ——

    [Fact]
    public async Task Cycle_ClosedThroughAFiveMaterialChain_IsRejectedWithTheFullPath()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        var chain = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            chain.Add(await MaterialAsync(client, unit, "M" + i, "self_made"));
        }

        var leaf = await MaterialAsync(client, unit, "LEAF", "purchased");
        for (var i = 0; i < 4; i++)
        {
            var child = i == 3 ? chain[4] : chain[i + 1];
            await SubmitAsync(client, await CreateBomAsync(client, chain[i], [Line(child, "1"), Line(leaf, "1")]));
        }

        // M1 → M2 → M3 → M4 → M5 已生效；让 M5 用 M1 就闭合成环
        using var response = await PostBomAsync(client, chain[4], [Line(leaf, "1"), Line(chain[0], "1")]);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest, "common.validation.failed");
        var error = problem["errors"]!.AsArray().Single(item => item!["code"]!.GetValue<string>() == "basedata.bom.circular_reference")!;
        error["field"]!.GetValue<string>().ShouldBe("lines[1].childMaterialId", "指出是哪一行造成的循环");
        error["args"]!["path"]!.GetValue<string>().ShouldBe("M5 → M1 → M2 → M3 → M4 → M5");
    }

    [Fact]
    public async Task Cycle_FormedByActivationOrder_IsRejectedAtSubmit_AndInactiveBomsDoNotCount()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        var a = await MaterialAsync(client, unit, "CYC-A", "self_made");
        var b = await MaterialAsync(client, unit, "CYC-B", "self_made");
        var c = await MaterialAsync(client, unit, "CYC-C", "self_made");

        // 三份草稿互不生效时都能保存；依次生效到第三份时才闭合成环
        var ab = await CreateBomAsync(client, a, [Line(b, "1")]);
        var bc = await CreateBomAsync(client, b, [Line(c, "1")]);
        var ca = await CreateBomAsync(client, c, [Line(a, "1")]);
        await SubmitAsync(client, ab);
        await SubmitAsync(client, bc);

        using var rejected = await client.PostAsJsonAsync($"{Boms}/{ca}/submit", new { }, CancellationToken);
        var problem = await ReadProblemAsync(rejected, HttpStatusCode.BadRequest, "common.validation.failed");
        problem["errors"]!.AsArray().Single(item => item!["code"]!.GetValue<string>() == "basedata.bom.circular_reference")!["args"]!["path"]!.GetValue<string>()
            .ShouldBe("CYC-C → CYC-A → CYC-B → CYC-C");
        (await GetAsync(client, ca))["values"]!["status"]!.GetValue<string>().ShouldBe("draft", "被拒绝的提交不改变单据状态");

        // B 的 BOM 失效后链路断开，C → A 不再成环
        using var deactivate = await client.PostAsJsonAsync($"{Boms}/{bc}/deactivate", new { }, CancellationToken);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));
        await SubmitAsync(client, ca);
        (await GetAsync(client, ca))["values"]!["status"]!.GetValue<string>().ShouldBe("active");
    }

    [Fact]
    public async Task Cycle_ExistingStructure_StillExpandsWithoutLooping_AndSharedChildrenAreNotCycles()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        var top = await MaterialAsync(client, unit, "TOP", "self_made");
        var left = await MaterialAsync(client, unit, "LEFT", "self_made");
        var right = await MaterialAsync(client, unit, "RIGHT", "self_made");
        var shared = await MaterialAsync(client, unit, "SHARED", "purchased");

        // 菱形结构：TOP → LEFT / RIGHT → SHARED，同一子件被两条分支共用不是循环
        await SubmitAsync(client, await CreateBomAsync(client, left, [Line(shared, "2")]));
        await SubmitAsync(client, await CreateBomAsync(client, right, [Line(shared, "3")]));
        var topBom = await CreateBomAsync(client, top, [Line(left, "1"), Line(right, "1")]);
        await SubmitAsync(client, topBom);

        var expanded = await ExpandAsync(client, topBom);

        expanded["nodes"]!.AsArray().Select(node => $"{node!["materialCode"]!.GetValue<string>()}={node["cumulativeQty"]!.GetValue<string>()}")
            .ShouldBe(["LEFT=1", "SHARED=2", "RIGHT=1", "SHARED=3"]);
    }

    // —— 版本切换 ——

    [Fact]
    public async Task VersionSwitch_ChangesTheExpansionOfHigherLevelBoms_OnlyWhenTheNewVersionIsActivated()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        var product = await MaterialAsync(client, unit, "PROD", "self_made");
        var part = await MaterialAsync(client, unit, "PART", "self_made");
        var screw = await MaterialAsync(client, unit, "SCREW", "purchased");
        var bolt = await MaterialAsync(client, unit, "BOLT", "purchased");

        var partV1 = await CreateBomAsync(client, part, [Line(screw, "2")]);
        await SubmitAsync(client, partV1);
        var productBom = await CreateBomAsync(client, product, [Line(part, "3")]);
        await SubmitAsync(client, productBom);
        (await LeafsAsync(client, productBom)).ShouldBe(["SCREW=6"]);

        // 新版本是草稿：展开仍按生效的旧版
        var partV2 = await NewVersionAsync(client, partV1);
        await UpdateLinesAsync(client, partV2, [Line(bolt, "5")]);
        (await LeafsAsync(client, productBom)).ShouldBe(["SCREW=6"], "草稿版本不影响展开");

        // 新版生效：旧版自动失效，上层 BOM 的展开立即切到新版
        await SubmitAsync(client, partV2);
        (await GetAsync(client, partV1))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
        (await LeafsAsync(client, productBom)).ShouldBe(["BOLT=15"]);
        (await LeafsAsync(client, partV2)).ShouldBe(["BOLT=5"]);
        (await LeafsAsync(client, partV1)).ShouldBe(["SCREW=2"], "失效的版本仍可按自己的结构查看");

        // 反查跟随生效版本：旧件不再被使用，新件被 PART 使用
        (await WhereUsedCodesAsync(client, screw)).ShouldBeEmpty();
        (await WhereUsedCodesAsync(client, bolt)).ShouldBe(["PART"]);

        // 从失效版本再建新版并生效，可以回到原来的结构（版本号顺延，旧版再次失效）
        var partV3 = await NewVersionAsync(client, partV1);
        await SubmitAsync(client, partV3);
        (await GetAsync(client, partV2))["values"]!["status"]!.GetValue<string>().ShouldBe("inactive");
        (await GetAsync(client, partV3))["values"]!["versionNo"]!.GetValue<string>().ShouldBe("V3");
        (await LeafsAsync(client, productBom)).ShouldBe(["SCREW=6"]);

        // 最后一个生效版本失效后，PART 没有生效结构：作为末级件，不再展开出下层
        using var deactivate = await client.PostAsJsonAsync($"{Boms}/{partV3}/deactivate", new { }, CancellationToken);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK, await deactivate.Content.ReadAsStringAsync(CancellationToken));
        var finalNodes = (await ExpandAsync(client, productBom))["nodes"]!.AsArray();
        finalNodes.Select(node => node!["materialCode"]!.GetValue<string>()).ShouldBe(["PART"]);
        finalNodes.Single()!["hasChildren"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task VersionSwitch_KeepsExactlyOneActiveBomPerParent_AcrossManyVersions()
    {
        using var client = fixture.CreateClient();
        var unit = await MaterialTestData.UnitAsync(client, CancellationToken);
        var parent = await MaterialAsync(client, unit, "MULTI", "self_made");
        var child = await MaterialAsync(client, unit, "CHILD", "purchased");

        var ids = new List<Guid> { await CreateBomAsync(client, parent, [Line(child, "1")]) };
        await SubmitAsync(client, ids[0]);
        for (var i = 1; i < 5; i++)
        {
            var next = await NewVersionAsync(client, ids[^1]);
            await SubmitAsync(client, next);
            ids.Add(next);
        }

        var statuses = new List<string>();
        foreach (var id in ids)
        {
            statuses.Add((await GetAsync(client, id))["values"]!["status"]!.GetValue<string>());
        }

        statuses.ShouldBe(["inactive", "inactive", "inactive", "inactive", "active"]);
        var versionNos = new List<string>();
        foreach (var id in ids)
        {
            versionNos.Add((await GetAsync(client, id))["values"]!["versionNo"]!.GetValue<string>());
        }

        versionNos.ShouldBe(["V1", "V2", "V3", "V4", "V5"]);
    }

    // —— 辅助 ——

    private static async Task<List<string>> LeafsAsync(HttpClient client, Guid bomId)
    {
        var nodes = (await ExpandAsync(client, bomId))["nodes"]!.AsArray();
        return [.. nodes.Where(node => !node!["hasChildren"]!.GetValue<bool>()).Select(node => $"{node!["materialCode"]!.GetValue<string>()}={node["cumulativeQty"]!.GetValue<string>()}")];
    }

    private static async Task<List<string>> WhereUsedCodesAsync(HttpClient client, Guid materialId)
    {
        var result = await client.GetFromJsonAsync<JsonObject>($"{Boms}/where-used/{materialId}?status=active", CancellationToken);
        return [.. result!["items"]!.AsArray().Select(item => item!["parentMaterialCode"]!.GetValue<string>())];
    }

    private static async Task<JsonObject> ExpandAsync(HttpClient client, Guid bomId)
    {
        using var response = await client.GetAsync($"{Boms}/{bomId}/expand", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<Guid> NewVersionAsync(HttpClient client, Guid fromBomId)
    {
        using var response = await client.PostAsJsonAsync($"{Boms}/{fromBomId}/versions", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task UpdateLinesAsync(HttpClient client, Guid bomId, IEnumerable<JsonObject> lines)
    {
        var current = await GetAsync(client, bomId);
        using var response = await client.PutAsJsonAsync(
            $"{Boms}/{bomId}",
            new { version = current["version"]!.GetValue<long>(), values = new JsonObject { ["lines"] = new JsonArray([.. lines.Select(line => (JsonNode)line)]) } },
            CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<JsonObject> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonObject>($"{Boms}/{id}", CancellationToken))!;

    private static async Task SubmitAsync(HttpClient client, Guid id)
    {
        using var response = await client.PostAsJsonAsync($"{Boms}/{id}/submit", new { }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static JsonObject Line(Guid child, string qty) => new() { ["childMaterialId"] = child, ["qty"] = qty };

    private static Task<HttpResponseMessage> PostBomAsync(HttpClient client, Guid parent, IEnumerable<JsonObject> lines)
    {
        var values = new JsonObject
        {
            ["code"] = "BOM-" + Guid.CreateVersion7().ToString("N")[^12..],
            ["parentMaterialId"] = parent,
            ["lines"] = new JsonArray([.. lines.Select(line => (JsonNode)line)]),
        };
        return client.PostAsJsonAsync(Boms, new { values }, CancellationToken);
    }

    private static async Task<Guid> CreateBomAsync(HttpClient client, Guid parent, IEnumerable<JsonObject> lines)
    {
        using var response = await PostBomAsync(client, parent, lines);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
    }

    private static async Task<Guid> MaterialAsync(HttpClient client, Guid unit, string code, string type)
    {
        using var response = await client.PostAsJsonAsync(Materials, new { values = new { code, name = code, materialType = type, uomId = unit, status = "active" } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["id"]!.GetValue<Guid>();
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
