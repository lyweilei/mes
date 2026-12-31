using BuildingBlocks.Errors;

namespace Platform.Kernel.Attachments;

/// <summary>
/// 可挂附件的业务对象（BE-109，F-K11）：由模块在 <c>IAppModule.AttachmentObjects</c> 声明。
/// 上传需要 <see cref="ManagePermission"/>，下载 / 查看需要 <see cref="ViewPermission"/>；允许的类型与单个文件大小上限按对象配置。
/// </summary>
/// <param name="ObjectCode">业务对象代码，以模块代码开头，如 <c>basedata.material</c>。</param>
/// <param name="ViewPermission">查看 / 下载附件所需的功能权限。</param>
/// <param name="ManagePermission">上传 / 删除附件所需的功能权限。</param>
public sealed record AttachmentObjectDefinition(string ObjectCode, string ViewPermission, string ManagePermission)
{
    /// <summary>默认单个文件上限（MB，PRD F-K11 默认 20MB）。</summary>
    public const int DefaultMaxSizeMb = 20;

    /// <summary>默认允许的扩展名（小写，带点）：图片、PDF、Office 文档、常见图纸与文本。可执行文件、脚本、网页不在其中。</summary>
    public static IReadOnlyList<string> DefaultAccept { get; } =
    [
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".csv",
        ".dwg", ".dxf", ".step", ".stp", ".iges", ".igs", ".stl",
        ".zip",
    ];

    /// <summary>允许的扩展名，省略用 <see cref="DefaultAccept"/>。</summary>
    public IReadOnlyList<string>? Accept { get; init; }

    /// <summary>单个文件上限（MB），省略用 <see cref="DefaultMaxSizeMb"/>。</summary>
    public int? MaxSizeMb { get; init; }

    public IReadOnlyList<string> EffectiveAccept => Accept is { Count: > 0 } ? Accept : DefaultAccept;

    public int EffectiveMaxSizeMb => MaxSizeMb is > 0 ? MaxSizeMb.Value : DefaultMaxSizeMb;
}

/// <summary>附件的元信息。</summary>
public sealed record AttachmentInfo(Guid Id, string ObjectCode, string FileName, string ContentType, long Size, bool IsImage);

/// <summary>
/// 附件服务（模块在保存带附件字段的单据时用）：附件值是附件 ID，业务表只存 ID，文件在对象存储里。
/// </summary>
public interface IAttachmentService
{
    /// <summary>
    /// 校验这些 ID 都是本租户已上传完成、且属于 <paramref name="objectCode"/> 的附件；不满足的返回 <c>validation.reference_invalid</c> 字段错误。
    /// </summary>
    Task<Result> CheckAsync(string objectCode, string fieldKey, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>取元信息（<c>display</c> 展示文件名用）；不存在的 ID 不出现在结果里。</summary>
    Task<IReadOnlyDictionary<Guid, AttachmentInfo>> GetInfosAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

/// <summary>
/// 读取附件内容（服务端渲染用，如打印把图片印进 PDF，ADR 0098）。只返回本租户已就绪的图片类附件；本接口没有权限判断：
/// ID 来自单据数据时，调用方已通过单据的查看权限拿到；ID 由用户直接提交时，调用方必须用 <c>objectCode</c> 限定附件所属对象。Scoped。
/// </summary>
public interface IAttachmentContentReader
{
    /// <summary>
    /// 读取图片文件内容（png / jpg / jpeg / webp / gif / bmp / svg）。不存在、未就绪、不是图片、超过 <paramref name="maxBytesEach"/>
    /// 或所属对象不是 <paramref name="objectCode"/>（不为空时）的 ID 不出现在结果里。ID 数量不限，内部分批读取。
    /// </summary>
    Task<IReadOnlyDictionary<Guid, byte[]>> ReadImagesAsync(IReadOnlyCollection<Guid> ids, string? objectCode, long maxBytesEach, CancellationToken cancellationToken);
}

/// <summary>一个已上传完成的附件，供全量数据导出打包（BE-407）。</summary>
/// <param name="Id">附件 ID。</param>
/// <param name="ObjectCode">所属业务对象代码。</param>
/// <param name="FileName">原始文件名。</param>
/// <param name="Size">字节数。</param>
/// <param name="StorageKey">对象存储键。</param>
public sealed record AttachmentExportItem(Guid Id, string ObjectCode, string FileName, long Size, string StorageKey);

/// <summary>按租户枚举全部已就绪附件（只给内核的全量数据导出用，没有权限判断：调用方负责确认操作人是租户管理员）。Scoped。</summary>
public interface IAttachmentExportSource
{
    /// <summary>
    /// 按 ID 升序读取当前租户的已就绪附件，从 <paramref name="afterId"/>（不含）之后取最多 <paramref name="limit"/> 条；
    /// 游标分页，附件很多时不会一次读入内存。
    /// </summary>
    Task<IReadOnlyList<AttachmentExportItem>> ListReadyAsync(Guid? afterId, int limit, CancellationToken cancellationToken);
}

/// <summary>对象存储（MinIO / S3 兼容）。实现不感知租户，调用方负责把租户放进对象键。</summary>
public interface IObjectStorage
{
    /// <summary>生成直传（PUT）的预签名地址。</summary>
    PresignedRequest CreateUploadUrl(string key, string contentType, TimeSpan lifetime);

    /// <summary>生成下载（GET）的预签名地址；<paramref name="fileName"/> 写进 <c>Content-Disposition</c>。</summary>
    string CreateDownloadUrl(string key, string fileName, string contentType, bool preview, TimeSpan lifetime);

    /// <summary>对象大小（字节）；对象不存在返回 <see langword="null"/>。</summary>
    Task<long?> GetSizeAsync(string key, CancellationToken cancellationToken);

    /// <summary>服务端写入对象（后台任务生成的结果文件，如导出的 xlsx）；已存在则覆盖。</summary>
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>服务端读取对象（后台任务读上传的导入文件）；调用方负责释放返回的流。对象不存在时抛出 <see cref="FileNotFoundException"/>。</summary>
    Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken);

    /// <summary>删除对象，不存在不报错。</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>预签名请求：客户端按 <see cref="Method"/> 请求 <see cref="Url"/> 并带上 <see cref="Headers"/>。</summary>
public sealed record PresignedRequest(string Url, string Method, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ExpiresAt);
