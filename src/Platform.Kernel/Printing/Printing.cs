using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Kernel.Printing;

/// <summary>
/// 模块声明的「可打印的业务对象」（F-K08，BE-302）：一个对象可有多套打印模板。模块须同时注册同代码的 <see cref="IPrintDataSource"/>。
/// 显示名资源键 <c>ui.{对象代码}.title</c>（与导出同一约定）。
/// </summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.material</c>。</param>
public sealed record PrintObjectDefinition(string ObjectCode)
{
    /// <summary>打印本对象所需的功能权限；省略则登录即可打印（数据本身仍受数据源的数据范围过滤）。</summary>
    public string? PrintPermission { get; init; }

    /// <summary>明细表（如 BOM 的明细行、工艺路线的工序行）：模板里的「表格」元素按 <see cref="PrintDetailDefinition.Key"/> 绑定。</summary>
    public IReadOnlyList<PrintDetailDefinition> Details { get; init; } = [];
}

/// <summary>可打印对象的一个明细表。</summary>
/// <param name="Key">明细表键，与 <see cref="PrintRecord.Details"/> 的键一致，如 <c>lines</c>。</param>
/// <param name="ObjectCode">明细行所属的业务对象（其字段清单供设计器列出可选列）；明细行不是业务对象时为空。</param>
public sealed record PrintDetailDefinition(string Key, string? ObjectCode = null);

/// <summary>
/// 一条待打印的记录：所有值都已是「可直接印出的文本」（引用显示名、选项名、按字段小数位格式化的数量、本地化的日期），
/// 渲染器不再做格式化（数量舍入只能由内核完成，方案 §5.1）。键同表单字段键：预置字段 camelCase，自定义字段 <c>ext.{编码}</c>。
/// </summary>
/// <param name="Id">记录 ID。</param>
/// <param name="Values">表头字段值。</param>
public sealed record PrintRecord(Guid Id, IReadOnlyDictionary<string, string?> Values)
{
    /// <summary>明细表行：键为 <see cref="PrintDetailDefinition.Key"/>，行内是列键 → 文本，按行号顺序。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> Details { get; init; } =
        new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>();

    /// <summary>
    /// 引用字段展开值（ADR 0098）：键为路径 <c>引用字段.被引用字段</c>（至多 2 层，如 <c>materialId.categoryId.name</c>），值同样是可直接印出的文本。
    /// 数据源只需提供模板用到的路径；没有的路径按空印。
    /// </summary>
    public IReadOnlyDictionary<string, string?> Related { get; init; } = new Dictionary<string, string?>();

    /// <summary>图片 / 附件字段的文件：字段键 → 附件 ID（按显示顺序）。渲染器经内核附件服务取文件；多图模式按此展开。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Guid>> Attachments { get; init; } = new Dictionary<string, IReadOnlyList<Guid>>();

    /// <summary>明细行的图片 / 附件：明细表键 → 每行（与 <see cref="Details"/> 同序）的「列键 → 附件 ID」。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<Guid>>>> DetailAttachments { get; init; } =
        new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<Guid>>>>();
}

/// <summary>
/// 打印数据源：模块为每个可打印对象实现一个（Scoped，在租户上下文内调用）。
/// 实现负责租户隔离与数据权限：要在租户事务内读取，范围外或不存在的 ID 不出现在结果里（接口据此返回 404，不泄露存在性）。
/// </summary>
public interface IPrintDataSource
{
    /// <summary>对应的 <see cref="PrintObjectDefinition.ObjectCode"/>。</summary>
    string ObjectCode { get; }

    /// <summary>按 ID 读取记录。调用方保证 <paramref name="ids"/> 不重复；返回顺序不限，渲染器按请求顺序重排。</summary>
    Task<IReadOnlyList<PrintRecord>> LoadAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);
}

/// <summary>模块随租户开通预置的打印模板（FE-306）：版面按模块自己声明的打印对象的字段键编写。</summary>
/// <param name="ObjectCode">所属打印对象。</param>
/// <param name="Name">模板名称（纸面之外的管理名称，对象内唯一）。</param>
/// <param name="IsDefault">对象还没有默认模板时是否设为默认。</param>
/// <param name="Layout">版面。</param>
public sealed record PrintPresetTemplate(string ObjectCode, string Name, bool IsDefault, PrintLayoutV2 Layout);

/// <summary>开通租户时由业务模块调用的打印模板初始化入口（需要租户上下文）。</summary>
public interface IPrintTemplateProvisioning
{
    /// <summary>
    /// 写入预置模板，幂等：对象内已有同名模板的不覆盖（租户可能已改过）；<see cref="PrintPresetTemplate.IsDefault"/> 只在该对象还没有默认模板时生效。
    /// 版面未通过校验、或对象未声明为可打印，抛 <see cref="InvalidOperationException"/>（预置内容是代码，错误应在测试里暴露）。
    /// </summary>
    /// <param name="presets">要写入的模板。</param>
    /// <param name="actorId">记为创建者的用户（租户管理员）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task EnsureAsync(IReadOnlyList<PrintPresetTemplate> presets, Guid actorId, CancellationToken cancellationToken);
}

/// <summary>注册打印数据源。</summary>
public static class PrintServiceCollectionExtensions
{
    /// <summary>注册一个打印数据源（Scoped）。在 <c>IAppModule.RegisterServices</c> 中调用。</summary>
    public static IServiceCollection AddPrintDataSource<TSource>(this IServiceCollection services)
        where TSource : class, IPrintDataSource
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrintDataSource, TSource>());
        return services;
    }
}

/// <summary>打印的错误码（docs/standards/04 §5 kernel）。</summary>
public static class PrintErrors
{
    /// <summary>业务对象没有声明为可打印，或没有注册打印数据源。</summary>
    public static readonly ErrorCode ObjectNotPrintable = new("kernel.print.object_not_printable", ErrorKind.NotFound);

    /// <summary>模板名称在对象内已存在。</summary>
    public static readonly ErrorCode NameDuplicate = new("kernel.print.template_name_duplicate", ErrorKind.BusinessRule);

    /// <summary>对象没有任何可用的打印模板。</summary>
    public static readonly ErrorCode NoTemplate = new("kernel.print.no_template", ErrorKind.BusinessRule);

    /// <summary>条码 / 二维码的内容无法编码（空，或一维码含非 ASCII 字符）；参数 <c>index</c> 为记录在请求中的序号（从 1 起）。</summary>
    public static readonly ErrorCode BarcodeInvalid = new("kernel.print.barcode_invalid", ErrorKind.BusinessRule);

    /// <summary>系统模板不可编辑、不可删除，只能复制。</summary>
    public static readonly ErrorCode TemplateSystemReadonly = new("kernel.print.template_system_readonly", ErrorKind.BusinessRule);

    /// <summary>租户的模板数量已达上限；参数 <c>max</c>。</summary>
    public static readonly ErrorCode TemplateLimit = new("kernel.print.template_limit", ErrorKind.BusinessRule);

    /// <summary>导入的模板文件无法识别（不是模板、版本不对或内容损坏）。</summary>
    public static readonly ErrorCode TemplateImportInvalid = new("kernel.print.template_import_invalid", ErrorKind.BusinessRule);

    /// <summary>一次同步打印的记录数超过上限。</summary>
    public static readonly ErrorCode TooManyRecords = new("kernel.print.too_many_records", ErrorKind.BusinessRule);
}
