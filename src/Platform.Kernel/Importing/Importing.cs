using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Kernel.Importing;

/// <summary>
/// 模块声明的「可导入的业务对象」（F-K09，BE-303）。导入列取自对象的新建表单 Schema（预置字段 + 可导入的自定义字段，已应用字段权限），
/// 主从结构取自 <c>BusinessObjectDefinition.Details</c>：明细在文件的另一个工作表里，用主表的 <see cref="KeyField"/> 关联。
/// 模块须同时注册同代码的 <see cref="IImportHandler"/>。显示名资源键 <c>ui.{对象代码}.title</c>（与导出同一约定）。
/// </summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.material</c>。</param>
public sealed record ImportObjectDefinition(string ObjectCode)
{
    /// <summary>导入所需的功能权限；省略则登录即可导入（写入本身仍由处理器按业务规则校验）。</summary>
    public string? ImportPermission { get; init; }

    /// <summary>
    /// 在文件中标识一条记录的表头字段键（如 <c>code</c>）。有明细的对象必须声明：明细行靠它找到所属的表头；
    /// 声明后，文件内该字段值重复的行被拒绝。没有明细的对象可省略。
    /// </summary>
    public string? KeyField { get; init; }

    /// <summary>不开放导入的字段键（表头字段或明细列均按键匹配，如由系统编码规则生成的编码）。</summary>
    public IReadOnlyList<string> ExcludedFields { get; init; } = [];
}

/// <summary>导入模式（PRD F-K09）。</summary>
public static class ImportModes
{
    /// <summary>部分导入（默认）：失败行跳过，成功行正常落库。</summary>
    public const string Partial = "partial";

    /// <summary>整批导入：只要有一行失败，整批都不落库。</summary>
    public const string AllOrNothing = "all";

    public static IReadOnlyList<string> All { get; } = [Partial, AllOrNothing];
}

/// <summary>
/// 一条待导入的记录。<see cref="Values"/> 的结构同保存请求 <c>SaveRecordRequest.Values</c>（契约 §6.2）：预置字段按键，
/// 自定义字段在 <c>ext</c> 对象下，数量为十进制字符串，日期为 <c>YYYY-MM-DD</c>，日期时间为带偏移的 ISO 8601，选项为选项值。
/// 引用类字段文件里只有显示文本，内核无法反查记录，原样放在 <see cref="References"/>，由处理器解析成记录 ID 后再写入。
/// </summary>
/// <param name="RowNumber">记录在文件中的行号（表头为第 1 行，数据从第 2 行起），用于回执与错误定位。</param>
public sealed record ImportRecord(int RowNumber)
{
    /// <summary>字段值（已按字段类型转换、已通过表单规则校验，引用字段除外）。</summary>
    public IReadOnlyDictionary<string, JsonElement> Values { get; init; } = new Dictionary<string, JsonElement>();

    /// <summary>引用字段的显示文本：字段键（表头字段、自定义字段 <c>ext.{编码}</c>）→ 文件中的文本；空单元格不出现。</summary>
    public IReadOnlyDictionary<string, string> References { get; init; } = new Dictionary<string, string>();

    /// <summary>明细行：子表键 → 行（行里的 <see cref="RowNumber"/> 是明细工作表中的行号）。没有明细的对象为空。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ImportRecord>> Details { get; init; } = new Dictionary<string, IReadOnlyList<ImportRecord>>();
}

/// <summary>
/// 导入处理器：模块为每个可导入对象实现一个（Scoped，在租户上下文内以提交人身份调用）。
/// 内核负责读文件、按字段类型转换与校验表单规则；处理器负责业务规则（唯一性、引用解析、状态前置条件）与落库，
/// 落库应复用新建用例，保证与页面新建同一套校验、编码规则与操作日志。
/// </summary>
public interface IImportHandler
{
    /// <summary>对应的 <see cref="ImportObjectDefinition.ObjectCode"/>。</summary>
    string ObjectCode { get; }

    /// <summary>
    /// 只校验、不落库（试导入与正式导入的校验阶段都会调用）：引用解析、唯一性等需要读库的规则。
    /// 失败结果里的 <see cref="AppError.FieldErrors"/> 的 <c>Field</c> 用字段键（明细行错误用 <c>{子表键}.{字段键}</c> 或 <c>{子表键}</c>），回执据此显示列名。
    /// </summary>
    Task<Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken);

    /// <summary>落库一条记录（含其明细），自带事务；失败不留下任何数据。部分导入逐条调用。</summary>
    Task<Result> SaveAsync(ImportRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// 在<b>同一个事务</b>里落库全部记录（整批导入）：任意一条失败即整体回滚并返回该失败。
    /// 实现用同一个 <c>TenantDbContext.ExecuteInTransactionAsync(…, commitWhen)</c> 包住对 <see cref="SaveAsync"/> 同等逻辑的循环即可，嵌套的新建用例会自动加入这个事务。
    /// </summary>
    Task<Result> SaveAllAsync(IReadOnlyList<ImportRecord> records, CancellationToken cancellationToken);
}

/// <summary>注册导入处理器。</summary>
public static class ImportServiceCollectionExtensions
{
    /// <summary>注册一个导入处理器（Scoped）。在 <c>IAppModule.RegisterServices</c> 中调用。</summary>
    public static IServiceCollection AddImportHandler<THandler>(this IServiceCollection services)
        where THandler : class, IImportHandler
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IImportHandler, THandler>());
        return services;
    }
}

/// <summary>导入的错误码（docs/standards/04 §5 kernel）。</summary>
public static class ImportErrors
{
    /// <summary>业务对象没有声明为可导入，或没有注册导入处理器。</summary>
    public static readonly ErrorCode ObjectNotImportable = new("kernel.import.object_not_importable", ErrorKind.NotFound);

    /// <summary>上传的不是可读取的 xlsx 文件，或工作表缺失。</summary>
    public static readonly ErrorCode FileInvalid = new("kernel.import.file_invalid", ErrorKind.BusinessRule);

    /// <summary>文件超过大小上限。</summary>
    public static readonly ErrorCode FileTooLarge = new("kernel.import.file_too_large", ErrorKind.BusinessRule);

    /// <summary>文件的表头缺少必填列（与模板不一致）；参数 <c>sheet</c> 为工作表名，<c>columns</c> 为缺少的列名。</summary>
    public static readonly ErrorCode TemplateMismatch = new("kernel.import.template_mismatch", ErrorKind.BusinessRule);

    /// <summary>文件没有数据行。</summary>
    public static readonly ErrorCode NoRows = new("kernel.import.no_rows", ErrorKind.BusinessRule);

    /// <summary>数据行超过上限；参数 <c>max</c>。</summary>
    public static readonly ErrorCode TooManyRows = new("kernel.import.too_many_rows", ErrorKind.BusinessRule);
}
