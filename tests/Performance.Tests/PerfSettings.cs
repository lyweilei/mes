using System.Globalization;

namespace Performance.Tests;

/// <summary>运行参数，均可用环境变量覆盖，便于本地缩小规模调试或在更大数据量上复测。</summary>
public static class PerfSettings
{
    /// <summary>NF-01：列表查询（含自定义字段筛选）P95 阈值。</summary>
    public static readonly TimeSpan P95Threshold = TimeSpan.FromMilliseconds(Int("MES_PERF_P95_MS", 2000));

    /// <summary>设为 1 才执行性能用例。</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("MES_RUN_PERF") == "1";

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
