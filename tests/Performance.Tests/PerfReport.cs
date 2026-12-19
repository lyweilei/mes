using System.Globalization;
using System.Text;

namespace Performance.Tests;

/// <summary>一个场景的统计结果（毫秒）。</summary>
public sealed record ScenarioResult(string Name, string Description, long Total, double P50, double P95, double Max, bool Passed);

public static class PerfStatistics
{
    /// <summary>最近秩法百分位：排序后取第 ⌈p·n⌉ 个。</summary>
    public static double Percentile(IReadOnlyList<double> samples, double percentile)
    {
        ArgumentOutOfRangeException.ThrowIfZero(samples.Count);
        var sorted = samples.Order().ToList();
        var rank = (int)Math.Ceiling(percentile * sorted.Count);
        return sorted[Math.Clamp(rank, 1, sorted.Count) - 1];
    }
}

/// <summary>Markdown 报告，便于贴进 PR 或基线记录。</summary>
public static class PerfReport
{
    public static string Render(IEnumerable<ScenarioResult> results, TimeSpan seedDuration)
    {
        var builder = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        builder.AppendLine("# 列表查询性能基线（QA-003）").AppendLine();
        builder.AppendLine(culture, $"- 时间：{TimeProvider.System.GetUtcNow():yyyy-MM-dd HH:mm} UTC");
        builder.AppendLine(culture, $"- 数据：被测租户 {PerfSettings.Rows:N0} 行物料 + 10 个自定义字段；另一租户 {PerfSettings.NoiseRows:N0} 行；造数 {seedDuration.TotalSeconds:F1} 秒");
        builder.AppendLine(culture, $"- 每场景预热 {PerfSettings.Warmup} 次、计时 {PerfSettings.Iterations} 次，串行；阈值 P95 < {PerfSettings.P95Threshold.TotalMilliseconds:F0} ms");
        builder.AppendLine(culture, $"- 环境：{Environment.ProcessorCount} 核，{System.Runtime.InteropServices.RuntimeInformation.OSDescription}").AppendLine();
        builder.AppendLine("| 场景 | 说明 | 命中行数 | P50 (ms) | P95 (ms) | 最大 (ms) | 结论 |");
        builder.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | --- |");
        foreach (var result in results)
        {
            builder.AppendLine(culture, $"| `{result.Name}` | {result.Description} | {result.Total:N0} | {result.P50:F0} | {result.P95:F0} | {result.Max:F0} | {(result.Passed ? "通过" : "**超阈值**")} |");
        }

        return builder.ToString();
    }

    public static string RenderCapacity(IEnumerable<ScenarioResult> results, TimeSpan seedDuration)
    {
        var builder = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        builder.AppendLine("# 容量与并发基线（QA-403）").AppendLine();
        builder.AppendLine(culture, $"- 时间：{TimeProvider.System.GetUtcNow():yyyy-MM-dd HH:mm} UTC");
        builder.AppendLine(culture, $"- 数据：物料 {PerfSettings.Rows:N0}；BOM {PerfSettings.BomHeaders:N0} 个 × {PerfSettings.LinesPerBom} 行 = {(long)PerfSettings.BomHeaders * PerfSettings.LinesPerBom:N0} 行明细；用户 {PerfSettings.Users:N0}；造数 {seedDuration.TotalSeconds:F1} 秒");
        builder.AppendLine(culture, $"- 环境：{Environment.ProcessorCount} 核，{System.Runtime.InteropServices.RuntimeInformation.OSDescription}（压测程序与被测宿主、数据库在同一台机器上）").AppendLine();
        builder.AppendLine("| 场景 | 说明 | 样本 / 命中 | P50 (ms) | P95 (ms) | 最大 (ms) | 结论 |");
        builder.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | --- |");
        foreach (var result in results)
        {
            builder.AppendLine(culture, $"| `{result.Name}` | {result.Description} | {result.Total:N0} | {result.P50:F0} | {result.P95:F0} | {result.Max:F0} | {(result.Passed ? "通过" : "**超阈值**")} |");
        }

        return builder.ToString();
    }
}
