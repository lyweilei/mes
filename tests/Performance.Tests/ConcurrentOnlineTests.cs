using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Performance.Tests;

/// <summary>
/// NF-10 容量基线（QA-403）：N 个在线用户并发点击物料列表（默认首页与「名称包含」交替），每人每约 10 秒点一次。
/// 开关：<c>MES_PERF_CAPACITY=1</c>；用户数档位 <c>MES_PERF_USERS</c>（逗号分隔，默认 200,300）；每人请求数 <c>MES_PERF_REQUESTS_PER_USER</c>（默认 6）；
/// 点击间隔 <c>MES_PERF_THINK_MS</c>（默认 10000）。经真实宿主计时，含序列化，不含网关。
/// </summary>
public class ConcurrentOnlineTests(PerfFixture fixture)
{
    private const string QueryPath = "/api/basedata/materials/query";
    private const string SkipReason = "容量压测默认跳过：设 MES_RUN_PERF=1 与 MES_PERF_CAPACITY=1 执行（QA-403）";

    private static readonly object[] _bodies =
    [
        new { },
        new { filters = new[] { new { field = "name", @operator = "contains", value = "支架" } } },
    ];

    public static bool CapacityEnabled =>
        PerfSettings.Enabled && Environment.GetEnvironmentVariable("MES_PERF_CAPACITY") == "1";

    [Fact(Skip = SkipReason, SkipType = typeof(ConcurrentOnlineTests), SkipUnless = nameof(CapacityEnabled))]
    public async Task ConcurrentOnline_ListP95_IsUnderThreshold()
    {
        var levels = (Environment.GetEnvironmentVariable("MES_PERF_USERS") ?? "200,300")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToList();
        var requestsPerUser = EnvInt("MES_PERF_REQUESTS_PER_USER", 6);
        var thinkMs = EnvInt("MES_PERF_THINK_MS", 10_000);

        using var client = fixture.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            await QueryAsync(client, _bodies[i % _bodies.Length]); // 预热
        }

        var failures = new List<string>();
        foreach (var users in levels)
        {
            var samples = new List<double>[_bodies.Length];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = [];
            }

            var wall = Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(0, users).Select(user => RunUserAsync(user)));
            wall.Stop();

            var all = samples.SelectMany(list => list).ToList();
            var rate = all.Count / wall.Elapsed.TotalSeconds;
            var line = $"users={users} requests={all.Count} rate={rate:F1}/s " + string.Join(
                " ", samples.Select((list, index) => $"body{index}: p50={PerfStatistics.Percentile(list, 0.5):F0}ms p95={PerfStatistics.Percentile(list, 0.95):F0}ms"));
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            Console.WriteLine("[capacity] " + line);

            var p95 = PerfStatistics.Percentile(all, 0.95);
            fixture.Results.Add(new ScenarioResult(
                $"online_{users}",
                $"{users} 人同时在线（每人约每 {thinkMs / 1000.0:F0} 秒一次，共 {all.Count} 次请求，{rate:F1} 请求/秒；默认首页与名称包含交替）",
                0,
                PerfStatistics.Percentile(all, 0.5),
                PerfStatistics.Percentile(all, 0.95),
                all.Max(),
                PerfStatistics.Percentile(all, 0.95) < PerfSettings.P95Threshold.TotalMilliseconds));

            if (p95 >= PerfSettings.P95Threshold.TotalMilliseconds)
            {
                failures.Add($"{users} 用户 P95 {p95:F0} ms");
            }

            async Task RunUserAsync(int user)
            {
                using var userClient = fixture.CreateClient();
                var random = new Random(user);
                await Task.Delay(random.Next(thinkMs), TestContext.Current.CancellationToken); // 错开起点
                for (var i = 0; i < requestsPerUser; i++)
                {
                    var which = (user + i) % _bodies.Length;
                    var elapsed = await QueryAsync(userClient, _bodies[which]);
                    lock (samples)
                    {
                        samples[which].Add(elapsed.TotalMilliseconds);
                    }

                    await Task.Delay((int)(thinkMs * (0.5 + random.NextDouble())), TestContext.Current.CancellationToken);
                }
            }
        }

        failures.ShouldBeEmpty(string.Join("; ", failures));
    }

    private static async Task<TimeSpan> QueryAsync(HttpClient client, object body)
    {
        var started = TimeProvider.System.GetTimestamp();
        using var response = await client.PostAsJsonAsync(QueryPath, body, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var elapsed = TimeProvider.System.GetElapsedTime(started);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        using var document = JsonDocument.Parse(text);
        document.RootElement.GetProperty("total").GetInt64().ShouldBeGreaterThan(0);
        return elapsed;
    }

    private static int EnvInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value > 0 ? value : fallback;
}
