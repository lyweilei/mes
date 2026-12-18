using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Platform.Kernel.Schemas;

/// <summary>明细子表的渲染方式（契约 §4.4，1.2，ADR 0064）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DetailLayout>))]
public enum DetailLayout
{
    /// <summary>可编辑表格（默认）。</summary>
    [JsonStringEnumMemberName("table")]
    Table,

    /// <summary>选择器：子表主体渲染为多选控件，已选目标即各行 <c>pickerColumn</c> 的值（多选引用的表达）。</summary>
    [JsonStringEnumMemberName("picker")]
    Picker,
}

/// <summary>字段类型（契约 §3.1，对应 PRD F-K01 的字段类型）。创建后不可变更。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FieldType>))]
public enum FieldType
{
    /// <summary>单行文本，值为 string。</summary>
    [JsonStringEnumMemberName("text")]
    Text,

    /// <summary>多行文本，值为 string。</summary>
    [JsonStringEnumMemberName("textarea")]
    Textarea,

    /// <summary>整数，值为 JSON number（JS 安全整数范围内）。</summary>
    [JsonStringEnumMemberName("integer")]
    [SuppressMessage("Naming", "CA1720", Justification = "与契约中的类型名一一对应")]
    Integer,

    /// <summary>小数，值为十进制字符串，如 "12.500000"。</summary>
    [JsonStringEnumMemberName("decimal")]
    [SuppressMessage("Naming", "CA1720", Justification = "与契约中的类型名一一对应")]
    Decimal,

    /// <summary>日期，值为 YYYY-MM-DD。</summary>
    [JsonStringEnumMemberName("date")]
    Date,

    /// <summary>日期时间，值为 ISO 8601 带偏移。</summary>
    [JsonStringEnumMemberName("datetime")]
    DateTime,

    /// <summary>单选，值为选项值。</summary>
    [JsonStringEnumMemberName("select")]
    Select,

    /// <summary>多选，值为选项值数组。</summary>
    [JsonStringEnumMemberName("multiSelect")]
    MultiSelect,

    /// <summary>开关，值为 boolean。</summary>
    [JsonStringEnumMemberName("switch")]
    Switch,

    /// <summary>引用其他业务对象，值为被引用记录的 UUID。</summary>
    [JsonStringEnumMemberName("reference")]
    Reference,

    /// <summary>引用其他业务对象（多个），值为被引用记录的 UUID 数组（不重复）；只开放给预置字段。</summary>
    [JsonStringEnumMemberName("multiReference")]
    MultiReference,

    /// <summary>附件，值为附件 UUID 数组。</summary>
    [JsonStringEnumMemberName("attachment")]
    Attachment,

    /// <summary>计算字段，只读，只在服务端求值。</summary>
    [JsonStringEnumMemberName("formula")]
    Formula,
}

/// <summary>字段来源（契约 §3.2）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FieldSource>))]
public enum FieldSource
{
    /// <summary>预置字段，键为 camelCase。</summary>
    [JsonStringEnumMemberName("system")]
    System,

    /// <summary>自定义字段，存于 ext jsonb，键为 <c>ext.{编码}</c>。</summary>
    [JsonStringEnumMemberName("custom")]
    Custom,
}

/// <summary>表单模式（契约 §4）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FormMode>))]
public enum FormMode
{
    /// <summary>新建：使用 defaultValue。</summary>
    [JsonStringEnumMemberName("create")]
    Create,

    /// <summary>编辑。</summary>
    [JsonStringEnumMemberName("edit")]
    Edit,

    /// <summary>查看：全部字段只读。</summary>
    [JsonStringEnumMemberName("view")]
    View,
}

/// <summary>筛选运算符（契约 §7.2）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FilterOperator>))]
public enum FilterOperator
{
    /// <summary>等于。</summary>
    [JsonStringEnumMemberName("eq")]
    Eq,

    /// <summary>不等于（不含空值）。</summary>
    [JsonStringEnumMemberName("ne")]
    Ne,

    /// <summary>包含：文本子串（不区分大小写）；多选含有该选项。</summary>
    [JsonStringEnumMemberName("contains")]
    Contains,

    /// <summary>不包含（不含空值）。</summary>
    [JsonStringEnumMemberName("notContains")]
    NotContains,

    /// <summary>开头是（不区分大小写）。</summary>
    [JsonStringEnumMemberName("startsWith")]
    StartsWith,

    /// <summary>属于；多选为「有交集」。</summary>
    [JsonStringEnumMemberName("in")]
    In,

    /// <summary>不属于；多选为「无交集」（不含空值）。</summary>
    [JsonStringEnumMemberName("notIn")]
    NotIn,

    /// <summary>大于。</summary>
    [JsonStringEnumMemberName("gt")]
    Gt,

    /// <summary>大于等于。</summary>
    [JsonStringEnumMemberName("gte")]
    Gte,

    /// <summary>小于。</summary>
    [JsonStringEnumMemberName("lt")]
    Lt,

    /// <summary>小于等于。</summary>
    [JsonStringEnumMemberName("lte")]
    Lte,

    /// <summary>范围 [from, to]；datetime 为 [from, to)。</summary>
    [JsonStringEnumMemberName("between")]
    Between,

    /// <summary>为空：null、空字符串、空数组。</summary>
    [JsonStringEnumMemberName("isEmpty")]
    IsEmpty,

    /// <summary>不为空。</summary>
    [JsonStringEnumMemberName("isNotEmpty")]
    IsNotEmpty,
}

/// <summary>排序方向（契约 §7.3）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SortDirection>))]
public enum SortDirection
{
    /// <summary>升序。</summary>
    [JsonStringEnumMemberName("asc")]
    Asc,

    /// <summary>降序。</summary>
    [JsonStringEnumMemberName("desc")]
    Desc,
}

/// <summary>冻结列位置（契约 §5.2）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ColumnFixed>))]
public enum ColumnFixed
{
    /// <summary>冻结在左侧。</summary>
    [JsonStringEnumMemberName("left")]
    Left,

    /// <summary>冻结在右侧。</summary>
    [JsonStringEnumMemberName("right")]
    Right,
}

/// <summary>列表视图范围（契约 §5.3）。</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ListViewScope>))]
public enum ListViewScope
{
    /// <summary>个人视图。</summary>
    [JsonStringEnumMemberName("personal")]
    Personal,

    /// <summary>管理员发布的公共视图。</summary>
    [JsonStringEnumMemberName("public")]
    Public,
}
