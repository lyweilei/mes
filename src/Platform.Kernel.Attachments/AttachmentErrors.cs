using BuildingBlocks.Errors;

namespace Platform.Kernel.Attachments;

/// <summary>附件错误码（docs/standards/04 §5 kernel）。</summary>
public static class AttachmentErrors
{
    /// <summary>文件类型不在该对象允许的范围内。参数：<c>ext</c>。</summary>
    public static readonly ErrorCode TypeNotAllowed = new("kernel.attachment.type_not_allowed", ErrorKind.BusinessRule);

    /// <summary>文件超过单个文件上限。参数：<c>max</c>（MB）。</summary>
    public static readonly ErrorCode TooLarge = new("kernel.attachment.too_large", ErrorKind.BusinessRule);

    /// <summary>确认上传时对象存储里还没有这个文件。</summary>
    public static readonly ErrorCode NotUploaded = new("kernel.attachment.not_uploaded", ErrorKind.BusinessRule);

    /// <summary>对象存储里的文件大小与申请时声明的不一致，上传已作废，请重新上传。</summary>
    public static readonly ErrorCode SizeMismatch = new("kernel.attachment.size_mismatch", ErrorKind.BusinessRule);
}
