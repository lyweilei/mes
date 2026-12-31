using BuildingBlocks.Errors;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Formulas;

/// <summary>公式里的值类型。字段类型到公式类型见 <see cref="FormulaTypes.FromFieldType"/>。</summary>
public enum FormulaType
{
    /// <summary>数字（整数与小数统一为 <see cref="decimal"/>）。</summary>
    Number,

    /// <summary>文本。</summary>
    Text,

    /// <summary>布尔。</summary>
    Boolean,

    /// <summary>日期（<see cref="DateOnly"/>）。</summary>
    Date,

    /// <summary>日期时间（<see cref="DateTimeOffset"/>）。</summary>
    DateTime,
}

/// <summary>字段类型与公式类型的对应。</summary>
public static class FormulaTypes
{
    /// <summary>公式可引用 / 可返回的字段类型到公式类型；多选、引用、附件、计算字段本身不能直接参与公式，返回 <see langword="null"/>（计算字段请传其结果类型）。</summary>
    public static FormulaType? FromFieldType(FieldType type) => type switch
    {
        FieldType.Integer or FieldType.Decimal or FieldType.Money => FormulaType.Number,
        FieldType.Text or FieldType.Textarea or FieldType.Select => FormulaType.Text,
        FieldType.Switch => FormulaType.Boolean,
        FieldType.Date => FormulaType.Date,
        FieldType.DateTime => FormulaType.DateTime,
        _ => null,
    };
}

/// <summary>公式可引用的字段：字段键（如 <c>prep_hours</c>、<c>ext.color</c>）→ 公式类型。键区分大小写。</summary>
public sealed class FormulaSchema
{
    private readonly Dictionary<string, FormulaType> _fields;

    public FormulaSchema(IEnumerable<KeyValuePair<string, FormulaType>> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        _fields = new Dictionary<string, FormulaType>(fields, StringComparer.Ordinal);
    }

    public static FormulaSchema Empty { get; } = new([]);

    public IReadOnlyCollection<string> Keys => _fields.Keys;

    public bool TryGetType(string key, out FormulaType type) => _fields.TryGetValue(key, out type);
}

/// <summary>保存前检查的结果：公式的类型与引用的字段（调用方据此排序求值、做依赖检查）。</summary>
/// <param name="Type">公式本身的类型。</param>
/// <param name="References">引用的字段键，按首次出现顺序、去重。</param>
public sealed record FormulaCheckResult(FormulaType Type, IReadOnlyList<string> References);

/// <summary>求值结果；公式结果为空时 <see cref="Value"/> 为 <see langword="null"/>（<c>Result&lt;T&gt;</c> 不能携带空值，故包一层）。</summary>
public readonly record struct FormulaValue(object? Value);

/// <summary>内置函数说明，供公式编辑器（FE-202）补全与提示。说明文案资源键 <c>formula.kernel.function.{name}</c>。</summary>
/// <param name="Name">函数名（大写）。</param>
/// <param name="Signature">签名，如 <c>ROUND(数值, 位数)</c> 的英文形式 <c>ROUND(number, scale)</c>。</param>
public sealed record FormulaFunctionInfo(string Name, string Signature)
{
    public string DescriptionKey => $"formula.kernel.function.{Name.ToLowerInvariant()}";
}

/// <summary>
/// 公式引擎（F-K06）：解析、类型检查、编译为表达式树并缓存，求值只在服务端。
/// 语法见 ADR 0060；引擎无状态、线程安全，不访问数据库与租户数据，值由调用方传入。
/// </summary>
public interface IFormulaEngine
{
    /// <summary>内置函数清单。</summary>
    IReadOnlyList<FormulaFunctionInfo> Functions { get; }

    /// <summary>保存前检查：语法、字段引用、函数与参数类型，以及结果类型与字段类型一致（<paramref name="resultType"/>，即计算字段的结果类型）。</summary>
    Result<FormulaCheckResult> Check(string expression, FormulaSchema schema, FieldType resultType);

    /// <summary>
    /// 求值。<paramref name="values"/> 缺失的键视为空值；数字接受 decimal / 整型 / 十进制字符串，
    /// 返回值：decimal 字段为 <see cref="decimal"/>（不舍入，由调用方按字段位数处理）、integer 为 <see cref="long"/>（四舍五入）、
    /// text 为 <see cref="string"/>、switch 为 <see cref="bool"/>、date 为 <see cref="DateOnly"/>、datetime 为 <see cref="DateTimeOffset"/>；结果为空时 <see cref="FormulaValue.Value"/> 为 <see langword="null"/>。
    /// </summary>
    Result<FormulaValue> Evaluate(string expression, FormulaSchema schema, FieldType resultType, IReadOnlyDictionary<string, object?> values);
}

/// <summary>公式错误码（docs/standards/04 §5 kernel）。</summary>
public static class FormulaErrors
{
    /// <summary>语法错误。参数：<c>line</c>、<c>column</c>（从 1 起）。</summary>
    public static readonly ErrorCode SyntaxError = new("kernel.formula.syntax_error", ErrorKind.BusinessRule);

    /// <summary>结果类型与字段类型不一致，或运算 / 函数参数的类型不对。</summary>
    public static readonly ErrorCode TypeMismatch = new("kernel.formula.type_mismatch", ErrorKind.BusinessRule);

    /// <summary>引用了不存在（或不可用于公式）的字段。参数：<c>field</c>。</summary>
    public static readonly ErrorCode UnknownField = new("kernel.formula.unknown_field", ErrorKind.BusinessRule);

    /// <summary>引用了不存在的函数。参数：<c>function</c>。</summary>
    public static readonly ErrorCode UnknownFunction = new("kernel.formula.unknown_function", ErrorKind.BusinessRule);

    /// <summary>函数参数个数或取值不对。参数：<c>function</c>。</summary>
    public static readonly ErrorCode ArgumentInvalid = new("kernel.formula.argument_invalid", ErrorKind.BusinessRule);

    /// <summary>公式过长或嵌套过深。参数：<c>max</c>（最大长度）。</summary>
    public static readonly ErrorCode TooComplex = new("kernel.formula.too_complex", ErrorKind.BusinessRule);

    /// <summary>求值时除数为 0。</summary>
    public static readonly ErrorCode DivisionByZero = new("kernel.formula.division_by_zero", ErrorKind.BusinessRule);

    /// <summary>求值失败（数值溢出、取值类型不对、参数超出范围等）。</summary>
    public static readonly ErrorCode EvaluationFailed = new("kernel.formula.evaluation_failed", ErrorKind.BusinessRule);
}
