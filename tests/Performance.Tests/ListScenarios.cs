namespace Performance.Tests;

/// <summary>一个计时场景：请求体即物料查询接口的 <c>ListQueryRequest</c>。</summary>
/// <param name="Name">场景代码，用作用例名与报告行。</param>
/// <param name="Description">场景说明（报告用）。</param>
/// <param name="Body">请求体。</param>
public sealed record ListScenario(string Name, string Description, object Body)
{
    public override string ToString() => Name;
}

/// <summary>
/// 覆盖列表页的典型用法：默认首页、预置 / 自定义字段的各类筛选（按设计可走 GIN 的等于 / 多选含有，与只能逐行计算的范围、模糊匹配都有）、按自定义字段排序、
/// 组合筛选、最后一页（OFFSET 最大）。
/// </summary>
public static class ListScenarios
{
    public static readonly IReadOnlyList<ListScenario> All =
    [
        new("default_first_page", "默认排序（编码）首页，每页 20", new { }),
        new("last_page_200", "深分页：每页 200、第 500 页（OFFSET 99800，10 万行时即最后一页）", new { page = 500, pageSize = 200 }),
        new("sort_code_desc", "按编码降序首页", new { sort = new[] { Sort("code", "desc") } }),
        new("system_name_contains", "预置字段：名称包含「支架」", Body(Filter("name", "contains", "支架"))),
        new("system_code_starts_with", "预置字段：编码开头为 M-05", Body(Filter("code", "startsWith", "M-05"))),
        new("custom_text_contains", "自定义文本：客户料号包含 123（不区分大小写）", Body(Filter("ext.customer_part_no", "contains", "123"))),
        new("custom_text_eq", "自定义文本：规格型号等于某值", Body(Filter("ext.spec", "eq", "50x50"))),
        new("custom_text_in", "自定义文本：规格型号在两个值之中", Body(Filter("ext.spec", "in", new[] { "50x50", "51x51" }))),
        new("custom_select_eq", "自定义单选：等级等于 b", Body(Filter("ext.grade", "eq", "b"))),
        new("custom_multiselect_contains", "自定义多选：颜色含 red", Body(Filter("ext.colors", "contains", "red"))),
        new("custom_integer_between", "自定义整数：最小包装数 1000–2000", Body(Filter("ext.qty", "between", new object?[] { 1000, 2000 }))),
        new("custom_decimal_gt", "自定义小数：参考单价 > 900", Body(Filter("ext.price", "gt", "900"))),
        new("custom_date_between", "自定义日期：首次供货日期在 2026 年一季度", Body(Filter("ext.supply_date", "between", new object?[] { "2026-01-01", "2026-03-31" }))),
        new("custom_is_empty", "自定义文本：客户料号为空", Body(Filter("ext.customer_part_no", "isEmpty", null))),
        new("sort_custom_decimal_desc", "按自定义小数（参考单价）降序", new { sort = new[] { Sort("ext.price", "desc") } }),
        new(
            "combined_custom_sort_50",
            "组合：名称包含「板」+ 等级 in (a,b) + 关键件 = 是，按客户料号降序，每页 50",
            new
            {
                filters = new[]
                {
                    Filter("name", "contains", "板"),
                    Filter("ext.grade", "in", new[] { "a", "b" }),
                    Filter("ext.key_part", "eq", true),
                },
                sort = new[] { Sort("ext.customer_part_no", "desc") },
                pageSize = 50,
            }),
    ];

    public static TheoryData<ListScenario> Data => [.. All];

    private static object Body(object filter) => new { filters = new[] { filter } };

    private static object Filter(string field, string op, object? value) => new { field, @operator = op, value };

    private static object Sort(string field, string direction) => new { field, direction };
}
