using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Performance.Tests;

/// <summary>
/// NF-01：10 万行量级、含自定义字段筛选，列表查询 P95 &lt; 2 秒。经真实宿主的物料查询接口
/// （认证 → 租户上下文 → 白名单校验 → Dapper SQL → RLS → 序列化）计时，不含网关与网络。
/// </summary>
public class ListQueryBaselineTests(PerfFixture fixture)
{
    private const string QueryPath = "/api/basedata/materials/query";
    private const string SkipReason = "性能基线默认跳过：设 MES_RUN_PERF=1 执行（QA-003）";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory(Skip = SkipReason, SkipType = typeof(PerfSettings), SkipUnless = nameof(PerfSettings.Enabled))]
    [MemberData(nameof(ListScenarios.Data), MemberType = typeof(ListScenarios))]
    public async Task ListQuery_P95_IsUnderThreshold(ListScenario scenario)
    {
        using var client = fixture.CreateClient();

        long total = 0;
        for (var i = 0; i < PerfSettings.Warmup; i++)
        {
            (total, _) = await TimedQueryAsync(client, scenario.Body);
        }

        var samples = new List<double>(PerfSettings.Iterations);
        for (var i = 0; i < PerfSettings.Iterations; i++)
        {
            var (_, elapsed) = await TimedQueryAsync(client, scenario.Body);
            samples.Add(elapsed.TotalMilliseconds);
        }

        var p95 = PerfStatistics.Percentile(samples, 0.95);
        var passed = p95 < PerfSettings.P95Threshold.TotalMilliseconds;
        fixture.Results.Add(new ScenarioResult(
            scenario.Name, scenario.Description, total, PerfStatistics.Percentile(samples, 0.5), p95, samples.Max(), passed));
        TestContext.Current.TestOutputHelper?.WriteLine($"{scenario.Name}: total={total} p95={p95:F0}ms");

        passed.ShouldBeTrue($"{scenario.Name} 的 P95 为 {p95:F0} ms，超过 {PerfSettings.P95Threshold.TotalMilliseconds:F0} ms");
    }

    /// <summary>计时包含读完整个响应体；返回命中总行数，用于确认筛选确实命中数据。</summary>
    private static async Task<(long Total, TimeSpan Elapsed)> TimedQueryAsync(HttpClient client, object body)
    {
        var started = TimeProvider.System.GetTimestamp();
        using var response = await client.PostAsJsonAsync(QueryPath, body, CancellationToken);
        var text = await response.Content.ReadAsStringAsync(CancellationToken);
        var elapsed = TimeProvider.System.GetElapsedTime(started);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        using var document = JsonDocument.Parse(text);
        return (document.RootElement.GetProperty("total").GetInt64(), elapsed);
    }
}
