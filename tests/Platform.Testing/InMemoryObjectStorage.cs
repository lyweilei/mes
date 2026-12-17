using System.Collections.Concurrent;
using Platform.Kernel.Attachments;

namespace Platform.Testing;

/// <summary>测试用对象存储：不碰网络。预签名地址只是个占位字符串；测试用 <see cref="Put"/> 模拟浏览器直传完成。</summary>
public sealed class InMemoryObjectStorage : IObjectStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Keys => [.. _objects.Keys];

    /// <summary>模拟直传：对象存储里出现一个 <paramref name="size"/> 字节的对象。</summary>
    public void Put(string key, long size) => _objects[key] = new byte[size];

    public PresignedRequest CreateUploadUrl(string key, string contentType, TimeSpan lifetime) =>
        new($"http://storage.test/{key}?upload", "PUT", new Dictionary<string, string>(StringComparer.Ordinal) { ["Content-Type"] = contentType }, TimeProvider.System.GetUtcNow() + lifetime);

    public string CreateDownloadUrl(string key, string fileName, string contentType, bool preview, TimeSpan lifetime) =>
        $"http://storage.test/{key}?download&preview={preview}";

    public Task<long?> GetSizeAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<long?>(_objects.TryGetValue(key, out var bytes) ? bytes.LongLength : null);

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        _objects[key] = buffer.ToArray();
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        _objects.TryGetValue(key, out var bytes)
            ? Task.FromResult<Stream>(new MemoryStream(bytes, writable: false))
            : throw new FileNotFoundException($"对象不存在：{key}");

    /// <summary>对象内容（测试断言用）；不存在返回 <see langword="null"/>。</summary>
    public byte[]? Read(string key) => _objects.TryGetValue(key, out var bytes) ? bytes : null;

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        _objects.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
