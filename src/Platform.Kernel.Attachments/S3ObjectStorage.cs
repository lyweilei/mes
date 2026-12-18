using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;

namespace Platform.Kernel.Attachments;

/// <summary>对象存储配置（配置节 <c>Storage</c>）。</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>服务端访问对象存储的地址（读大小、删除）。</summary>
    public string? Endpoint { get; set; }

    /// <summary>浏览器访问对象存储的地址（预签名地址用它签名）；省略则同 <see cref="Endpoint"/>。容器内外地址不同时才需要。</summary>
    public string? PublicEndpoint { get; set; }

    public string? AccessKey { get; set; }

    public string? SecretKey { get; set; }

    public string Bucket { get; set; } = "erp";

    public string Region { get; set; } = "us-east-1";
}

/// <summary>MinIO / S3 兼容存储：预签名在本地计算（不发网络请求），读大小与删除走内网地址。</summary>
internal sealed class S3ObjectStorage(IOptions<StorageOptions> options, TimeProvider timeProvider) : IObjectStorage, IDisposable
{
    private readonly Lazy<IAmazonS3> _internal = new(() => Create(options.Value, options.Value.Endpoint));
    private readonly Lazy<IAmazonS3> _public = new(() => Create(options.Value, options.Value.PublicEndpoint ?? options.Value.Endpoint));

    public PresignedRequest CreateUploadUrl(string key, string contentType, TimeSpan lifetime)
    {
        var expires = timeProvider.GetUtcNow() + lifetime;
        var url = _public.Value.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = options.Value.Bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            Protocol = PublicProtocol(),
            Expires = expires.UtcDateTime,
            ContentType = contentType,
        });
        return new PresignedRequest(url, "PUT", new Dictionary<string, string>(StringComparer.Ordinal) { ["Content-Type"] = contentType }, expires);
    }

    public string CreateDownloadUrl(string key, string fileName, string contentType, bool preview, TimeSpan lifetime) =>
        _public.Value.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = options.Value.Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Protocol = PublicProtocol(),
            Expires = (timeProvider.GetUtcNow() + lifetime).UtcDateTime,
            ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentType = contentType,
                ContentDisposition = ContentDisposition(preview, fileName),
            },
        });

    public async Task<long?> GetSizeAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await _internal.Value.GetObjectMetadataAsync(options.Value.Bucket, key, cancellationToken).ConfigureAwait(false);
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) =>
        await _internal.Value.PutObjectAsync(
            new PutObjectRequest { BucketName = options.Value.Bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false },
            cancellationToken).ConfigureAwait(false);

    public async Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            // 先读进内存再返回：避免把网络流的生命周期交给调用方（导入文件有大小上限）
            using var response = await _internal.Value.GetObjectAsync(options.Value.Bucket, key, cancellationToken).ConfigureAwait(false);
            var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            buffer.Position = 0;
            return buffer;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException($"对象不存在：{key}", exception);
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await _internal.Value.DeleteObjectAsync(options.Value.Bucket, key, cancellationToken).ConfigureAwait(false);

    public void Dispose()
    {
        if (_internal.IsValueCreated)
        {
            _internal.Value.Dispose();
        }

        if (_public.IsValueCreated)
        {
            _public.Value.Dispose();
        }
    }

    /// <summary>RFC 6266：ASCII 回退名 + UTF-8 编码的真实名。</summary>
    internal static string ContentDisposition(bool inline, string fileName)
    {
        var fallback = new string([.. fileName.Select(character => character is >= ' ' and < '\u007f' and not '"' and not '\\' and not '%' ? character : '_')]);
        return $"{(inline ? "inline" : "attachment")}; filename=\"{fallback}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
    }

    /// <summary>预签名地址的协议跟随浏览器访问地址：SDK 默认总是 https，对 http 的 MinIO（本地开发、内网）会让浏览器连不上。</summary>
    private Protocol PublicProtocol() =>
        Uri.TryCreate(options.Value.PublicEndpoint ?? options.Value.Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp
            ? Protocol.HTTP
            : Protocol.HTTPS;

    private static AmazonS3Client Create(StorageOptions storage, string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(storage.AccessKey) || string.IsNullOrWhiteSpace(storage.SecretKey))
        {
            throw new InvalidOperationException("对象存储未配置：需要 Storage:Endpoint、Storage:AccessKey、Storage:SecretKey。");
        }

        return new AmazonS3Client(
            new BasicAWSCredentials(storage.AccessKey, storage.SecretKey),
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = storage.Region });
    }
}
