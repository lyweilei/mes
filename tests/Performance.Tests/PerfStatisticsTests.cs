namespace Performance.Tests;

/// <summary>统计口径本身的单元测试，始终执行。</summary>
public class PerfStatisticsTests
{
    [Theory]
    [InlineData(0.95, 95)]
    [InlineData(0.5, 50)]
    [InlineData(1.0, 100)]
    [InlineData(0.001, 1)]
    public void Percentile_UsesNearestRank(double percentile, double expected)
    {
        var samples = Enumerable.Range(1, 100).Select(i => (double)(101 - i)).ToList();

        PerfStatistics.Percentile(samples, percentile).ShouldBe(expected);
    }

    [Fact]
    public void Percentile_OfEmpty_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => PerfStatistics.Percentile([], 0.95));
}
