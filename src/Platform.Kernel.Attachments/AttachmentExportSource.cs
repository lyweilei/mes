using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Attachments.Domain;
using Platform.Kernel.Attachments.Persistence;
using Platform.Kernel.Data;

namespace Platform.Kernel.Attachments;

/// <summary>全量数据导出（BE-407）用的附件枚举：租户隔离由租户上下文的全局过滤器与 RLS 保证，这里不写租户条件。</summary>
internal sealed class AttachmentExportSource(AttachmentDbContext db) : IAttachmentExportSource
{
    /// <summary>单次读取的上限，防止调用方传入过大的页。</summary>
    private const int MaxLimit = 1000;

    public Task<IReadOnlyList<AttachmentExportItem>> ListReadyAsync(Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit, 1, MaxLimit);
        return db.ExecuteInTransactionAsync<IReadOnlyList<AttachmentExportItem>>(
            async token =>
            {
                var query = db.Attachments.AsNoTracking().Where(item => item.Status == Attachment.StatusReady);
                if (afterId is { } cursor)
                {
                    query = query.Where(item => item.Id.CompareTo(cursor) > 0);
                }

                return await query
                    .OrderBy(item => item.Id)
                    .Take(take)
                    .Select(item => new AttachmentExportItem(item.Id, item.ObjectCode, item.FileName, item.Size, item.StorageKey))
                    .ToListAsync(token).ConfigureAwait(false);
            },
            cancellationToken);
    }
}
