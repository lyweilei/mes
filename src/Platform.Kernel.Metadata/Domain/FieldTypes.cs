using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Domain;

/// <summary>字段类型在数据库中的取值与 MVP 支持范围（ADR 0009）。</summary>
internal static class FieldTypes
{
    /// <summary>数据库取值（<c>text</c> + CHECK，docs/standards/06 §4），全部 15 种契约类型都预留。</summary>
    private static readonly Dictionary<FieldType, string> _storeNames = new()
    {
        [FieldType.Text] = "text",
        [FieldType.Textarea] = "textarea",
        [FieldType.Integer] = "integer",
        [FieldType.Decimal] = "decimal",
        [FieldType.Date] = "date",
        [FieldType.DateTime] = "datetime",
        [FieldType.Select] = "select",
        [FieldType.MultiSelect] = "multi_select",
        [FieldType.Switch] = "switch",
        [FieldType.Reference] = "reference",
        [FieldType.MultiReference] = "multi_reference",
        [FieldType.Attachment] = "attachment",
        [FieldType.Formula] = "formula",
        [FieldType.Money] = "money",
        [FieldType.Image] = "image",
    };

    private static readonly Dictionary<string, FieldType> _byStoreName =
        _storeNames.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    /// <summary>
    /// 自定义字段 MVP 可建的类型：契约 MVP（FE-005：文本、数字、日期、单选、多选、开关）。
    /// 引用字段、附件字段随 BE-110 开放；计算字段需要公式引擎（BE-202）。
    /// </summary>
    public static readonly IReadOnlySet<FieldType> CustomSupported = new HashSet<FieldType>
    {
        FieldType.Text,
        FieldType.Textarea,
        FieldType.Integer,
        FieldType.Decimal,
        FieldType.Money,
        FieldType.Date,
        FieldType.DateTime,
        FieldType.Select,
        FieldType.MultiSelect,
        FieldType.Switch,
        FieldType.Reference,
        FieldType.Attachment,
        FieldType.Image,
    };

    public static IEnumerable<string> AllStoreNames => _storeNames.Values;

    public static string ToStore(FieldType type) => _storeNames[type];

    public static FieldType FromStore(string value) =>
        _byStoreName.TryGetValue(value, out var type) ? type : throw new InvalidOperationException($"未知的字段类型：{value}");

    public static bool HasOptions(FieldType type) => type is FieldType.Select or FieldType.MultiSelect;

    public static bool HasLength(FieldType type) => type is FieldType.Text or FieldType.Textarea;

    public static bool HasRange(FieldType type) => type is FieldType.Integer or FieldType.Decimal or FieldType.Money;
}
