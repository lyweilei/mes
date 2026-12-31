using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Attachments.Domain;
using Platform.Kernel.Attachments.Persistence;
using Platform.Kernel.Data;

namespace Platform.Kernel.Attachments;

/// <summary>服务端读取图片附件的内容（打印渲染用）：租户隔离由租户上下文的全局过滤器与 RLS 保证，这里不写租户条件。</summary>
internal sealed class AttachmentContentReader(AttachmentDbContext db, IObjectStorage storage) : IAttachmentContentReader
{
    private const int MaxIds = 500;

    /// <summary>可读取的图片扩展名：浏览器可预览的位图，加上 SVG（打印时由渲染器解析，不在站内域下执行）。</summary>
    private static readonly HashSet<string> _imageExtensions = new(StringComparer.Ordinal) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg" };

    public async Task<IReadOnlyDictionary<Guid, byte[]>> ReadImagesAsync(IReadOnlyCollection<Guid> ids, string? objectCode, long maxBytesEach, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var result = new Dictionary<Guid, byte[]>();

        // 一次查询带的 ID 有上限，超出的分批查，不丢弃
        foreach (var batch in ids.Distinct().Chunk(MaxIds))
        {
            var wanted = batch.ToList();
            var items = await db.ExecuteInTransactionAsync<IReadOnlyList<ReadyFile>>(
                async token => await db.Attachments.AsNoTracking()
                    .Where(item => wanted.Contains(item.Id) && item.Status == Attachment.StatusReady && (objectCode == null || item.ObjectCode == objectCode))
                    .Select(item => new ReadyFile(item.Id, item.StorageKey, item.Extension, item.Size))
                    .ToListAsync(token).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);

            foreach (var file in items)
            {
                if (!_imageExtensions.Contains(file.Extension) || file.Size > maxBytesEach)
                {
                    continue;
                }

                try
                {
                    var stream = await storage.OpenReadAsync(file.StorageKey, cancellationToken).ConfigureAwait(false);
                    await using (stream.ConfigureAwait(false))
                    {
                        using var buffer = new MemoryStream();
                        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (buffer.Length <= maxBytesEach)
                        {
                            result[file.Id] = buffer.ToArray();
                        }
                    }
                }
                catch (FileNotFoundException)
                {
                    // 对象存储里没有文件：当作没有这张图
                }
            }
        }

        return result;
    }

    private sealed record ReadyFile(Guid Id, string StorageKey, string Extension, long Size);
}
