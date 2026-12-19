using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Performance.Tests;

/// <summary>
/// QA-403：NF-02 单据保存 P95 &lt; 1 秒、NF-10 容量基线（物料 10 万、BOM 明细 100 万行、用户 1000、同时在线 300 人）下的读写耗时。
/// 经真实宿主的接口计时，不含网关与网络；压测程序、宿主与数据库在同一台机器上，结果偏保守。
/// 默认跳过，设 <c>MES_RUN_PERF=1</c> 与 <c>MES_PERF_CAPACITY=1</c> 执行。
/// </summary>
public class CapacityTests(PerfFixture fixture)
{
    private const string SkipReason = "容量与并发压测默认跳过：设 MES_RUN_PERF=1 与 MES_PERF_CAPACITY=1 执行（QA-403）";
    private static readonly TimeSpan _readThreshold = PerfSettings.P95Threshold;
    private static readonly TimeSpan _saveThreshold = TimeSpan.FromSeconds(1);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact(Skip = SkipReason, SkipType = typeof(PerfSettings), SkipUnless = nameof(PerfSettings.CapacityEnabled))]
    public async Task Nf10_Reads_AtCapacityBaseline_AreUnderThreshold()
    {
        using var client = fixture.CreateClient();
        var bomId = fixture.BomIds[0];
        var childMaterialId = fixture.ChildMaterialIds[0];

        await MeasureReadAsync(client, "bom_list", "BOM 列表首页（100 万行明细的租户）", HttpMethod.Post, "/api/basedata/boms/query", new { });
        await MeasureReadAsync(client, "bom_list_filter", "BOM 列表按状态筛选「已生效」", HttpMethod.Post, "/api/basedata/boms/query", new { filters = new[] { new { field = "status", @operator = "eq", value = "active" } } });
        await MeasureReadAsync(client, "bom_detail_100", "BOM 详情（表头 + 100 行明细）", HttpMethod.Get, $"/api/basedata/boms/{bomId}", null);
        await MeasureReadAsync(client, "bom_expand_1", "BOM 展开 1 层", HttpMethod.Get, $"/api/basedata/boms/{bomId}/expand?levels=1", null);
        await MeasureReadAsync(client, "bom_expand_3", "BOM 展开 3 层", HttpMethod.Get, $"/api/basedata/boms/{bomId}/expand?levels=3", null);
        await MeasureReadAsync(client, "bom_where_used", "某物料的反查（被多少 BOM 用到）", HttpMethod.Get, $"/api/basedata/boms/where-used/{childMaterialId}?levels=1", null);
        await MeasureReadAsync(client, "user_list", $"用户列表首页（{PerfSettings.Users:N0} 个用户）", HttpMethod.Post, "/api/basedata/users/query", new { });
        await MeasureReadAsync(client, "user_list_search", "用户列表按名称包含筛选", HttpMethod.Post, "/api/basedata/users/query", new { filters = new[] { new { field = "name", @operator = "contains", value = "压测用户99" } } });
        await MeasureReadAsync(client, "material_list", "物料列表首页（容量数据全部在位）", HttpMethod.Post, "/api/basedata/materials/query", new { });
    }

    [Fact(Skip = SkipReason, SkipType = typeof(PerfSettings), SkipUnless = nameof(PerfSettings.CapacityEnabled))]
    public async Task Nf02_Saves_AtCapacityBaseline_AreUnderOneSecond()
    {
        using var client = fixture.CreateClient();

        var counter = 0;
        await MeasureAsync("save_material_create", "新增物料（含 3 个自定义字段）", _saveThreshold, async () => (await CreateMaterialAsync(client, Interlocked.Increment(ref counter))).Response);

        var created = await CreateMaterialAsync(client, 9_000_000);
        var version = created.Version;
        await MeasureAsync("save_material_update", "修改物料（带版本号）", _saveThreshold, async () =>
        {
            var response = await client.PutAsJsonAsync(
                $"/api/basedata/materials/{created.Id}", new { version, values = new { name = "改名" + Guid.CreateVersion7().ToString("N")[^6..] } }, CancellationToken);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                version = (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!["version"]!.GetValue<long>();
            }

            return response;
        });

        var bomCounter = 0;
        await MeasureAsync("save_bom_create_50", "新增 BOM（表头 + 50 行明细）", _saveThreshold, async () =>
        {
            var parent = await CreateMaterialAsync(client, 8_000_000 + Interlocked.Increment(ref bomCounter), "self_made");
            using var enable = await client.PostAsJsonAsync($"/api/basedata/materials/{parent.Id}/enable", new { version = parent.Version }, CancellationToken);
            enable.StatusCode.ShouldBe(HttpStatusCode.OK, await enable.Content.ReadAsStringAsync(CancellationToken));
            var lines = new JsonArray([.. fixture.ChildMaterialIds.Take(50).Select(child => (JsonNode)new JsonObject { ["childMaterialId"] = child, ["qty"] = "2" })]);
            // 计时只含 BOM 的保存，物料在上面单独建好
            var started = TimeProvider.System.GetTimestamp();
            var response = await client.PostAsJsonAsync(
                "/api/basedata/boms", new { values = new JsonObject { ["code"] = "PERF-" + Guid.CreateVersion7().ToString("N")[^12..], ["parentMaterialId"] = parent.Id, ["lines"] = lines } }, CancellationToken);
            var elapsed = TimeProvider.System.GetElapsedTime(started);
            return new TimedResponse(response, elapsed, response.IsSuccessStatusCode ? null : await response.Content.ReadAsStringAsync(CancellationToken));
        });
    }

    [Fact(Skip = SkipReason, SkipType = typeof(PerfSettings), SkipUnless = nameof(PerfSettings.CapacityEnabled))]
    public async Task Nf10_ConcurrentOnlineUsers_ReadAndSave_AreUnderThreshold()
    {
        // 从低到高逐档加压，画出拐点；验收看最高一档（NF-10 的同时在线人数），其余档只记录
        var levels = PerfSettings.OnlineLevels;
        var target = levels[^1];
        var targetPassed = true;
        foreach (var users in levels)
        {
            var passed = await RunOnlineLevelAsync(users);
            if (users == target)
            {
                targetPassed = passed;
            }
        }

        targetPassed.ShouldBeTrue($"{target} 人同时在线时有请求失败或 P95 超阈值，见报告");
    }

    /// <summary>一档并发：<paramref name="users"/> 个虚拟用户各自按「想一会儿 → 点一下」的节奏发请求；返回是否全部成功且各类请求 P95 达标。</summary>
    private async Task<bool> RunOnlineLevelAsync(int users)
    {
        var think = PerfSettings.ThinkTimeMs;
        var samples = new ConcurrentDictionary<string, ConcurrentBag<double>>();
        var failures = new ConcurrentBag<string>();
        var counter = 100_000 + (users * 1000);
        var started = TimeProvider.System.GetTimestamp();

        var tasks = Enumerable.Range(0, users).Select(user => Task.Run(async () =>
        {
            using var client = fixture.CreateClient();
            var random = new Random(user);
            for (var i = 0; i < PerfSettings.RequestsPerUser; i++)
            {
                await Task.Delay(random.Next(think / 2, think * 3 / 2), CancellationToken); // 用户看屏幕、想事情的间隔
                var pick = random.Next(100);
                var (name, send) = pick switch
                {
                    < 40 => ("material_list", (Func<Task<HttpResponseMessage>>)(() => client.PostAsJsonAsync("/api/basedata/materials/query", new { page = random.Next(1, 20), pageSize = 20 }, CancellationToken))),
                    < 55 => ("bom_list", () => client.PostAsJsonAsync("/api/basedata/boms/query", new { }, CancellationToken)),
                    < 70 => ("bom_detail", () => client.GetAsync($"/api/basedata/boms/{fixture.BomIds[random.Next(fixture.BomIds.Count)]}", CancellationToken)),
                    < 80 => ("user_list", () => client.PostAsJsonAsync("/api/basedata/users/query", new { }, CancellationToken)),
                    < 90 => ("material_filter", () => client.PostAsJsonAsync("/api/basedata/materials/query", new { filters = new[] { new { field = "name", @operator = "contains", value = "支架" } } }, CancellationToken)),
                    _ => ("material_create", async () => (await CreateMaterialAsync(client, Interlocked.Increment(ref counter))).Response),
                };

                var begin = TimeProvider.System.GetTimestamp();
                using var response = await send();
                var elapsed = TimeProvider.System.GetElapsedTime(begin).TotalMilliseconds;
                samples.GetOrAdd(name, _ => []).Add(elapsed);
                if (!response.IsSuccessStatusCode)
                {
                    failures.Add($"{name} → {(int)response.StatusCode}");
                }
            }
        }, CancellationToken)).ToList();
        await Task.WhenAll(tasks);
        var wall = TimeProvider.System.GetElapsedTime(started);

        var all = samples.Values.SelectMany(bag => bag).ToList();
        var allPassed = failures.IsEmpty;
        foreach (var (name, bag) in samples.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var values = bag.ToList();
            var threshold = name == "material_create" ? _saveThreshold : _readThreshold;
            var p95 = PerfStatistics.Percentile(values, 0.95);
            var passed = p95 < threshold.TotalMilliseconds;
            allPassed &= passed;
            fixture.CapacityResults.Add(new ScenarioResult(
                $"online{users}_{name}", $"{users} 人在线（平均 {think / 1000.0:0.#} 秒点一次）下的 {name}", values.Count, PerfStatistics.Percentile(values, 0.5), p95, values.Max(), passed));
        }

        var total = PerfStatistics.Percentile(all, 0.95);
        fixture.CapacityResults.Add(new ScenarioResult(
            $"online{users}_all",
            $"{users} 人在线：全部请求（{all.Count} 个，用时 {wall.TotalSeconds:F0} 秒，约 {all.Count / wall.TotalSeconds:F0} 次/秒，失败 {failures.Count}）",
            all.Count, PerfStatistics.Percentile(all, 0.5), total, all.Max(), failures.IsEmpty && total < _readThreshold.TotalMilliseconds));
        TestContext.Current.TestOutputHelper?.WriteLine($"{users} 人：{all.Count} 个请求，失败 {failures.Count}，P95 {total:F0} ms");
        return allPassed;
    }

    private async Task MeasureReadAsync(HttpClient client, string name, string description, HttpMethod method, string path, object? body) =>
        await MeasureAsync(name, description, _readThreshold, async () =>
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            var started = TimeProvider.System.GetTimestamp();
            var response = await client.SendAsync(request, CancellationToken);
            var text = await response.Content.ReadAsStringAsync(CancellationToken);
            return new TimedResponse(response, TimeProvider.System.GetElapsedTime(started), text);
        });

    private async Task MeasureAsync(string name, string description, TimeSpan threshold, Func<Task<HttpResponseMessage>> action) =>
        await MeasureAsync(name, description, threshold, async () =>
        {
            var started = TimeProvider.System.GetTimestamp();
            var response = await action();
            await response.Content.ReadAsStringAsync(CancellationToken);
            return new TimedResponse(response, TimeProvider.System.GetElapsedTime(started));
        });

    private async Task MeasureAsync(string name, string description, TimeSpan threshold, Func<Task<TimedResponse>> action)
    {
        for (var i = 0; i < PerfSettings.Warmup; i++)
        {
            (await action()).Response.Dispose();
        }

        var samples = new List<double>(PerfSettings.Iterations);
        long hits = 0;
        for (var i = 0; i < PerfSettings.Iterations; i++)
        {
            var timed = await action();
            timed.Response.IsSuccessStatusCode.ShouldBeTrue($"{name}：{(int)timed.Response.StatusCode} {timed.Body}");
            samples.Add(timed.Elapsed.TotalMilliseconds);
            if (timed.Body is { } text && text.StartsWith('{'))
            {
                using var document = JsonDocument.Parse(text);
                hits = document.RootElement.TryGetProperty("total", out var total) && total.ValueKind == JsonValueKind.Number ? total.GetInt64() : hits;
            }

            timed.Response.Dispose();
        }

        var p95 = PerfStatistics.Percentile(samples, 0.95);
        var passed = p95 < threshold.TotalMilliseconds;
        fixture.CapacityResults.Add(new ScenarioResult(name, description, hits > 0 ? hits : samples.Count, PerfStatistics.Percentile(samples, 0.5), p95, samples.Max(), passed));
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: p95={p95:F0}ms");
        passed.ShouldBeTrue($"{name} 的 P95 为 {p95:F0} ms，超过 {threshold.TotalMilliseconds:F0} ms");
    }

    private async Task<(HttpResponseMessage Response, Guid Id, long Version)> CreateMaterialAsync(HttpClient client, int number, string materialType = "purchased")
    {
        var values = new JsonObject
        {
            ["code"] = $"SAVE-{number:D7}-{Guid.CreateVersion7().ToString("N")[^4..]}",
            ["name"] = "压测物料" + number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["materialType"] = materialType,
            ["uomId"] = fixture.UnitId,
            ["ext"] = new JsonObject { ["customer_part_no"] = "CP-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture), ["grade"] = "a", ["qty"] = 10 },
        };
        var response = await client.PostAsJsonAsync("/api/basedata/materials", new { values }, CancellationToken);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            return (response, Guid.Empty, 0);
        }

        var text = await response.Content.ReadAsStringAsync(CancellationToken);
        var node = JsonNode.Parse(text)!;
        return (response, node["id"]!.GetValue<Guid>(), node["version"]!.GetValue<long>());
    }

    private sealed record TimedResponse(HttpResponseMessage Response, TimeSpan Elapsed, string? Body = null);
}
