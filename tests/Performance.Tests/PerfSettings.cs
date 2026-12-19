using System.Globalization;

namespace Performance.Tests;

/// <summary>运行参数，均可用环境变量覆盖，便于本地缩小规模调试或在更大数据量上复测。</summary>
public static class PerfSettings
{
    /// <summary>NF-01：列表查询（含自定义字段筛选）P95 阈值。</summary>
    public static readonly TimeSpan P95Threshold = TimeSpan.FromMilliseconds(Int("MES_PERF_P95_MS", 2000));

    /// <summary>设为 1 才执行性能用例。</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("MES_RUN_PERF") == "1";

    /// <summary>设为 1 才执行容量与并发用例（QA-403：NF-02 保存耗时、NF-10 容量基线与 300 人同时在线）；需要额外造 BOM 与用户数据。</summary>
    public static bool CapacityEnabled => Enabled && Environment.GetEnvironmentVariable("MES_PERF_CAPACITY") == "1";

    /// <summary>NF-10：单租户 BOM 表头数（每个表头带 <see cref="LinesPerBom"/> 行明细，默认 1 万 × 100 = 100 万行）。</summary>
    public static int BomHeaders => Int("MES_PERF_BOM_HEADERS", 10_000);

    public static int LinesPerBom => Int("MES_PERF_BOM_LINES", 100);

    /// <summary>NF-10：用户数。</summary>
    public static int Users => Int("MES_PERF_USERS", 1000);

    /// <summary>NF-10：同时在线人数（并发虚拟用户）。</summary>
    public static int OnlineUsers => Int("MES_PERF_ONLINE", 300);

    private static readonly int[] _defaultLevels = [50, 100, 200];

    /// <summary>并发用例逐档加压的在线人数，最后一档为验收档（<see cref="OnlineUsers"/>）；<c>MES_PERF_ONLINE_LEVELS</c> 用逗号分隔覆盖。</summary>
    public static IReadOnlyList<int> OnlineLevels =>
        Environment.GetEnvironmentVariable("MES_PERF_ONLINE_LEVELS") is { Length: > 0 } text
            ? [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(item => int.Parse(item, CultureInfo.InvariantCulture))]
            : [.. _defaultLevels.Where(level => level < OnlineUsers), OnlineUsers];

    /// <summary>每个虚拟用户在并发用例里发出的请求数。</summary>
    public static int RequestsPerUser => Int("MES_PERF_REQUESTS_PER_USER", 10);

    /// <summary>并发用例里每个虚拟用户两次请求之间的平均间隔（毫秒）：真实用户看屏幕、想事情，不会连续不停地点。</summary>
    public static int ThinkTimeMs => Int("MES_PERF_THINK_MS", 10_000);

    /// <summary>被测租户的物料行数（NF-10 容量基线：单租户物料 10 万条）。</summary>
    public static int Rows => Int("MES_PERF_ROWS", 100_000);

    /// <summary>另一个租户的物料行数：共享库里总有别的租户，被测查询必须靠 tenant_id 与 RLS 把它们排除。</summary>
    public static int NoiseRows => Int("MES_PERF_NOISE_ROWS", 100_000);

    /// <summary>每个场景的预热次数（不计入统计）。</summary>
    public static int Warmup => Int("MES_PERF_WARMUP", 3);

    /// <summary>每个场景的计时次数。</summary>
    public static int Iterations => Int("MES_PERF_ITERATIONS", 40);

    /// <summary>报告输出路径；默认在测试输出目录。</summary>
    public static string ReportPath =>
        Environment.GetEnvironmentVariable("MES_PERF_REPORT") is { Length: > 0 } path
            ? path
            : Path.Combine(AppContext.BaseDirectory, "perf-baseline.md");

    private static int Int(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
