using System.Text.Json;
using Platform.Kernel.Metadata.Lists;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.UnitTests.Lists;

/// <summary>大列表总数缓存（ADR 0093）：键必须带租户与筛选，小结果集不缓存，过期后重新计数。</summary>
public class ListTotalCacheTests
{
    private static readonly ListSchema _schema = ListTestFields.Schema();

    private static ListQuerySql Build(string name, int page = 1) =>
        ListQuerySqlBuilder.Build(
            ListTestFields.TableName,
            _schema,
            new ListQueryRequest
            {
                Filters = [new FilterCondition { Field = "code", Operator = FilterOperator.Contains, Value = JsonSerializer.SerializeToElement(name) }],
            },
            [],
            page,
            pageSize: 20);

    private static ListQuerySql InFilter(params string[] values) =>
        ListQuerySqlBuilder.Build(
            ListTestFields.TableName,
            _schema,
            new ListQueryRequest
            {
                Filters = [new FilterCondition { Field = "ext.text", Operator = FilterOperator.In, Value = JsonSerializer.SerializeToElement(values) }],
            },
            [],
            page: 1,
            pageSize: 20);

    [Fact]
    public void KeyFor_DifferentTenants_DoNotShareKey()
    {
        var sql = Build("支架");

        ListTotalCache.KeyFor(Guid.CreateVersion7(), ListTestFields.TableName, sql)
            .ShouldNotBe(ListTotalCache.KeyFor(Guid.CreateVersion7(), ListTestFields.TableName, sql));
    }

    [Fact]
    public void KeyFor_DifferentFilterValues_DoNotShareKey()
    {
        var tenant = Guid.CreateVersion7();

        ListTotalCache.KeyFor(tenant, ListTestFields.TableName, Build("支架"))
            .ShouldNotBe(ListTotalCache.KeyFor(tenant, ListTestFields.TableName, Build("底板")));
    }

    [Fact]
    public void KeyFor_DifferentPages_ShareKey()
    {
        var tenant = Guid.CreateVersion7();

        ListTotalCache.KeyFor(tenant, ListTestFields.TableName, Build("支架", page: 1))
            .ShouldBe(ListTotalCache.KeyFor(tenant, ListTestFields.TableName, Build("支架", page: 7)));
    }

    [Fact]
    public void KeyFor_ArrayElementsWithCommas_DoNotCollideWithSeparateElements()
    {
        var tenant = Guid.CreateVersion7();

        ListTotalCache.KeyFor(tenant, ListTestFields.TableName, InFilter("a,b"))
            .ShouldNotBe(ListTotalCache.KeyFor(tenant, ListTestFields.TableName, InFilter("a", "b")));
    }

    [Fact]
    public void Set_BelowThreshold_IsNotCached()
    {
        var cache = new ListTotalCache(TimeProvider.System);

        cache.Set("k", ListTotalCache.MinCachedTotal - 1);

        cache.TryGet("k", out _).ShouldBeFalse();
    }

    [Fact]
    public void TryGet_AfterTtl_Misses()
    {
        var clock = new ManualTimeProvider();
        var cache = new ListTotalCache(clock);
        cache.Set("k", 100_000);

        clock.Advance(ListTotalCache.Ttl - TimeSpan.FromSeconds(1));
        cache.TryGet("k", out var total).ShouldBeTrue();
        total.ShouldBe(100_000);

        clock.Advance(TimeSpan.FromSeconds(2));
        cache.TryGet("k", out _).ShouldBeFalse();
    }

    [Fact]
    public void Set_BeyondMaxEntries_StaysBounded()
    {
        var cache = new ListTotalCache(TimeProvider.System);

        for (var i = 0; i < ListTotalCache.MaxEntries + 10; i++)
        {
            cache.Set($"k{i}", 50_000);
        }

        cache.Count.ShouldBeLessThanOrEqualTo(ListTotalCache.MaxEntries);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
