using BuildingBlocks.Errors;

namespace Platform.Kernel.Numbering;

/// <summary>对象的编码方式（PRD F-K04）。</summary>
public enum NumberingMode
{
    /// <summary>系统自动编码，不接受手工输入。</summary>
    Auto,

    /// <summary>手工输入。</summary>
    Manual,

    /// <summary>自动编码，也可以手工改：提交了编码用提交的，没有提交由系统生成。</summary>
    AutoEditable,
}

/// <summary>编码段类型。</summary>
public enum NumberingSegmentKind
{
    /// <summary>固定前缀（任意位置的固定文字）。</summary>
    Prefix,

    /// <summary>日期段。</summary>
    Date,

    /// <summary>分类段：取自调用方提供的分类值（如物料分类编码）。</summary>
    Category,

    /// <summary>流水号：每个规则有且仅有一个。</summary>
    Serial,
}

/// <summary>日期段格式。</summary>
public enum NumberingDateFormat
{
    /// <summary>yyyy。</summary>
    Year,

    /// <summary>yyyyMM。</summary>
    YearMonth,

    /// <summary>yyyyMMdd。</summary>
    YearMonthDay,
}

/// <summary>流水号重置周期。</summary>
public enum NumberingReset
{
    Never,
    Daily,
    Monthly,
    Yearly,
}

/// <summary>一个编码段。只有与 <see cref="Kind"/> 对应的属性有意义。</summary>
public sealed record NumberingSegment
{
    public required NumberingSegmentKind Kind { get; init; }

    /// <summary>前缀文字（<see cref="NumberingSegmentKind.Prefix"/>）。</summary>
    public string? Text { get; init; }

    /// <summary>日期格式（<see cref="NumberingSegmentKind.Date"/>）。</summary>
    public NumberingDateFormat? DateFormat { get; init; }

    /// <summary>分类键（<see cref="NumberingSegmentKind.Category"/>），必须是对象声明过的分类。</summary>
    public string? CategoryKey { get; init; }

    /// <summary>流水号位数 1–12（<see cref="NumberingSegmentKind.Serial"/>），不足补零，超出报错、不会回绕。</summary>
    public int? Length { get; init; }

    /// <summary>流水号起始值，默认 1。</summary>
    public long? Start { get; init; }

    /// <summary>流水号重置周期，默认不重置。</summary>
    public NumberingReset? Reset { get; init; }
}

/// <summary>
/// 模块声明的「可配置编码规则的业务对象」。显示名资源键 <c>numbering.{对象代码}</c>，分类名 <c>numbering.{对象代码}.category.{键}</c>。
/// 租户没有配置规则时用 <see cref="DefaultMode"/> 与 <see cref="DefaultSegments"/>。
/// </summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.material</c>。</param>
public sealed record NumberingObjectDefinition(string ObjectCode)
{
    /// <summary>可作为分类段的分类键（如 <c>category</c>）；调用方生成编码时提供对应的值。</summary>
    public IReadOnlyList<string> CategoryKeys { get; init; } = [];

    public NumberingMode DefaultMode { get; init; } = NumberingMode.Manual;

    public IReadOnlyList<NumberingSegment> DefaultSegments { get; init; } = [];

    public string NameKey => $"numbering.{ObjectCode}";
}

/// <summary>生成编码时调用方提供的上下文。</summary>
public sealed record NumberingContext
{
    /// <summary>分类键 → 分类值（如物料分类编码）。分类段缺值时生成失败。</summary>
    public IReadOnlyDictionary<string, string>? Categories { get; init; }

    /// <summary>业务日期；为空取当前（北京时间，UTC+8）日期。</summary>
    public DateOnly? Date { get; init; }
}

/// <summary>编码规则错误码（docs/standards/04 §5 kernel）。</summary>
public static class NumberingErrors
{
    /// <summary>该对象的编码方式是手工输入，必须提交编码。</summary>
    public static readonly ErrorCode CodeRequired = new("kernel.numbering.code_required", ErrorKind.BusinessRule);

    /// <summary>对象没有可用的编码规则（没有配置、默认规则也为空），需手工填写编码。</summary>
    public static readonly ErrorCode RuleMissing = new("kernel.numbering.rule_missing", ErrorKind.BusinessRule);

    /// <summary>规则含分类段但没有提供分类值。参数：<c>category</c>。</summary>
    public static readonly ErrorCode CategoryRequired = new("kernel.numbering.category_required", ErrorKind.BusinessRule);

    /// <summary>分类值含非法字符或过长（只允许字母、数字、<c>-_./</c>，最长 30）。参数：<c>category</c>。</summary>
    public static readonly ErrorCode CategoryInvalid = new("kernel.numbering.category_invalid", ErrorKind.BusinessRule);

    /// <summary>流水号已用完（位数不够）；需在规则里增加位数。参数：<c>max</c>。</summary>
    public static readonly ErrorCode SerialExhausted = new("kernel.numbering.serial_exhausted", ErrorKind.BusinessRule);

    /// <summary>该对象没有声明编码规则。</summary>
    public static readonly ErrorCode ObjectUnknown = new("kernel.numbering.object_unknown", ErrorKind.NotFound);
}

/// <summary>编码生成服务（PRD F-K04）。流水按租户独立计数，并发不重号；生成的号不回收（回滚、作废、删除都不退号）。</summary>
public interface INumberingService
{
    /// <summary>当前对象的编码方式（租户未配置时为对象声明的默认值）。</summary>
    Task<Result<NumberingMode>> GetModeAsync(string objectCode, CancellationToken cancellationToken);

    /// <summary>生成下一个编码。流水在独立的短事务里递增，不受调用方事务回滚影响。</summary>
    Task<Result<string>> NextAsync(string objectCode, NumberingContext? context, CancellationToken cancellationToken);

    /// <summary>一次预分配连续的 <paramref name="count"/> 个号段（导入等批量场景），返回的编码按序排列。</summary>
    Task<Result<IReadOnlyList<string>>> NextBatchAsync(string objectCode, int count, NumberingContext? context, CancellationToken cancellationToken);

    /// <summary>
    /// 按编码方式确定新建记录的编码：手工模式必须提交；自动模式忽略提交的值；自动可改模式提交了用提交的，否则生成。
    /// 返回的编码不含唯一性检查（由调用方的唯一约束保证）。
    /// </summary>
    Task<Result<string>> ResolveCodeAsync(string objectCode, string? submitted, NumberingContext? context, CancellationToken cancellationToken);
}
