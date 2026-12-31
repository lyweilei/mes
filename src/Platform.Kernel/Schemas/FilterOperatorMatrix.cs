using System.Collections.Frozen;

namespace Platform.Kernel.Schemas;

/// <summary>
/// 类型 × 运算符矩阵（契约 §7.2）。权威副本为 <c>docs/contracts/samples/filter-operators.json</c>，
/// 前端 <c>packages/shared</c> 有同样一份，两端测试保证与之一致。每行第一项为默认运算符。
/// </summary>
public static class FilterOperatorMatrix
{
    private static readonly FilterOperator[] _numeric =
    [
        FilterOperator.Eq, FilterOperator.Ne, FilterOperator.Gt, FilterOperator.Gte, FilterOperator.Lt,
        FilterOperator.Lte, FilterOperator.Between, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty,
    ];

    private static readonly FilterOperator[] _choice =
    [
        FilterOperator.Eq, FilterOperator.Ne, FilterOperator.In, FilterOperator.NotIn, FilterOperator.IsEmpty,
        FilterOperator.IsNotEmpty,
    ];

    /// <summary>各类型允许的运算符；<c>formula</c> 不在表中，按结果类型取。</summary>
    public static FrozenDictionary<FieldType, IReadOnlyList<FilterOperator>> ByType { get; } =
        new Dictionary<FieldType, IReadOnlyList<FilterOperator>>
        {
            [FieldType.Text] =
            [
                FilterOperator.Contains, FilterOperator.Eq, FilterOperator.Ne, FilterOperator.NotContains,
                FilterOperator.StartsWith, FilterOperator.In, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty,
            ],
            [FieldType.Textarea] =
                [FilterOperator.Contains, FilterOperator.NotContains, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
            [FieldType.Integer] = _numeric,
            [FieldType.Decimal] = _numeric,
            [FieldType.Money] = _numeric,
            [FieldType.Date] =
            [
                FilterOperator.Between, FilterOperator.Eq, FilterOperator.Gte, FilterOperator.Lte,
                FilterOperator.IsEmpty, FilterOperator.IsNotEmpty,
            ],
            [FieldType.DateTime] =
                [FilterOperator.Between, FilterOperator.Gte, FilterOperator.Lt, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
            [FieldType.Select] = _choice,
            [FieldType.MultiSelect] =
                [FilterOperator.Contains, FilterOperator.In, FilterOperator.NotIn, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
            [FieldType.MultiReference] =
                [FilterOperator.Contains, FilterOperator.In, FilterOperator.NotIn, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
            [FieldType.Switch] = [FilterOperator.Eq],
            [FieldType.Reference] = _choice,
            [FieldType.Attachment] = [FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
            [FieldType.Image] = [FilterOperator.IsEmpty, FilterOperator.IsNotEmpty],
        }.ToFrozenDictionary();

    /// <summary>字段允许的运算符（计算字段按结果类型）。</summary>
    public static IReadOnlyList<FilterOperator> For(FieldBase field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return ByType.TryGetValue(field.EffectiveType, out var operators) ? operators : [];
    }

    /// <summary>不可排序的类型（契约 §7.3）。</summary>
    public static bool IsSortable(FieldType type) =>
        type is not (FieldType.MultiSelect or FieldType.MultiReference or FieldType.Textarea or FieldType.Attachment or FieldType.Image);
}
