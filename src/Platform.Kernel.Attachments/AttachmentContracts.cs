namespace Platform.Kernel.Attachments;

/// <summary>申请上传：先拿预签名地址，再由浏览器直传对象存储（不经过本服务）。</summary>
public sealed record RequestUploadRequest
{
    /// <summary>附件挂在哪个业务对象下，如 <c>basedata.material</c>；该对象须声明过可挂附件，且当前用户有它的上传权限。</summary>
    public string? ObjectCode { get; init; }

    /// <summary>原始文件名（含扩展名，至多 200 字）；路径与控制字符会被去掉。扩展名须在该对象允许的类型内。</summary>
    public string? FileName { get; init; }

    /// <summary>MIME 类型；省略时按扩展名推断。直传时必须原样带在 <c>Content-Type</c> 请求头里（已纳入签名）。</summary>
    public string? ContentType { get; init; }

    /// <summary>文件字节数，大于 0 且不超过该对象的单个文件上限；传完后服务端会核对对象的实际大小。</summary>
    public long? Size { get; init; }
}

/// <summary>上传凭证。</summary>
public sealed record UploadTicketDto
{
    /// <summary>附件 ID：传完并确认后，把它写进业务单据的附件字段。</summary>
    public required Guid Id { get; init; }

    /// <summary>直传地址：以 <see cref="UploadTargetDto.Method"/> 请求 <see cref="UploadTargetDto.Url"/>，带上 <see cref="UploadTargetDto.Headers"/>，请求体即文件内容。</summary>
    public required UploadTargetDto Upload { get; init; }
}

public sealed record UploadTargetDto
{
    public required string Url { get; init; }

    public required string Method { get; init; }

    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>附件元信息。</summary>
public sealed record AttachmentDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required string FileName { get; init; }

    public required string ContentType { get; init; }

    public required long Size { get; init; }

    /// <summary>是图片：可用 <c>inline=true</c> 的下载地址直接预览。</summary>
    public required bool IsImage { get; init; }

    /// <summary>已上传完成。<c>false</c> 表示只发放了上传地址、文件还没确认。</summary>
    public required bool IsReady { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>短时效下载地址。</summary>
public sealed record DownloadUrlDto
{
    public required string Url { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
