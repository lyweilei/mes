using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Attachments.Domain;

/// <summary>
/// 附件元信息，表 <c>kernel.attachment</c>：文件本身在对象存储里（键 <see cref="StorageKey"/>），业务表的附件字段只存本表的 ID。
/// 先 <c>pending</c>（已发放上传地址），客户端传完并确认、服务端核对对象大小后变为 <c>ready</c>。
/// </summary>
[Audited("kernel.attachment", Category = "data", LabelProperty = "FileName")]
internal sealed class Attachment : ITenantOwned, IVersioned
{
    public const string StatusPending = "pending";
    public const string StatusReady = "ready";
    public const int FileNameMaxLength = 200;

    private Attachment()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    public string FileName { get; private set; } = "";

    /// <summary>小写、带点的扩展名，如 <c>.pdf</c>。</summary>
    public string Extension { get; private set; } = "";

    public string ContentType { get; private set; } = "";

    /// <summary>字节数：pending 时是客户端声明的大小，ready 时是对象存储里核对过的大小。</summary>
    public long Size { get; private set; }

    /// <summary>对象存储键：<c>{租户}/{对象}/{ID}</c>，不含文件名。</summary>
    public string StorageKey { get; private set; } = "";

    public string Status { get; private set; } = StatusPending;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint Version { get; private set; }

    public bool IsReady => Status == StatusReady;

    public static Attachment Create(
        Guid tenantId, string objectCode, string fileName, string extension, string contentType, long size, DateTimeOffset now, Guid userId)
    {
        var id = Guid.CreateVersion7();
        return new Attachment
        {
            Id = id,
            ObjectCode = objectCode,
            FileName = fileName,
            Extension = extension,
            ContentType = contentType,
            Size = size,
            StorageKey = $"{tenantId:N}/{objectCode}/{id:N}",
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
        };
    }

    public void MarkReady(long actualSize, DateTimeOffset now)
    {
        Status = StatusReady;
        Size = actualSize;
        UpdatedAt = now;
    }
}
