using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Attachments.Domain;
using Platform.Kernel.Attachments.Persistence;
using Platform.Kernel.Errors;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Attachments;

/// <summary>全部模块声明的可挂附件对象。</summary>
internal sealed class AttachmentCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, AttachmentObjectDefinition> _items = modules.Modules
        .SelectMany(module => module.AttachmentObjects)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public AttachmentObjectDefinition? Find(string objectCode) => _items.GetValueOrDefault(objectCode);
}

/// <summary>
/// 附件用例（F-K11，BE-109）：申请上传（校验类型与大小、发预签名直传地址）→ 客户端直传 → 确认（核对对象大小）→ 短时效下载地址。
/// 上传 / 删除需要对象的 <see cref="AttachmentObjectDefinition.ManagePermission"/>，查看 / 下载需要 <see cref="AttachmentObjectDefinition.ViewPermission"/>。
/// </summary>
internal sealed class AttachmentService(
    AttachmentDbContext db,
    AttachmentCatalog catalog,
    IObjectStorage storage,
    IServiceProvider services,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IAttachmentService
{
    public static readonly TimeSpan UploadLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DownloadLifetime = TimeSpan.FromMinutes(5);
    private const int MaxIdsPerCheck = 200;

    public async Task<Result<UploadTicketDto>> RequestUploadAsync(RequestUploadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (request.ObjectCode is null || catalog.Find(request.ObjectCode) is not { } definition)
        {
            return AppError.NotFound($"业务对象 {request.ObjectCode} 不支持附件");
        }

        if (!await HasAsync(definition.ManagePermission, cancellationToken).ConfigureAwait(false))
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        var fileName = AttachmentRules.SanitizeFileName(request.FileName);
        var extension = fileName is null ? "" : AttachmentRules.ExtensionOf(fileName);
        if (AttachmentRules.Validate(definition, fileName, extension, request.Size) is { } invalid)
        {
            return invalid;
        }

        var contentType = AttachmentRules.ResolveContentType(extension, request.ContentType);
        var tenantId = tenantContext.TenantId!.Value; // RequireUser 已确认
        var attachment = Attachment.Create(tenantId, definition.ObjectCode, fileName!, extension, contentType, request.Size!.Value, timeProvider.GetUtcNow(), tenantContext.UserId!.Value);
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                db.Attachments.Add(attachment);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return 0;
            },
            cancellationToken).ConfigureAwait(false);

        var upload = storage.CreateUploadUrl(attachment.StorageKey, contentType, UploadLifetime);
        return new UploadTicketDto
        {
            Id = attachment.Id,
            Upload = new UploadTargetDto { Url = upload.Url, Method = upload.Method, Headers = upload.Headers, ExpiresAt = upload.ExpiresAt },
        };
    }

    /// <summary>确认上传完成：只有申请人能确认；核对对象存储里的实际大小，不一致则作废。已确认的重复确认直接返回。</summary>
    public async Task<Result<AttachmentDto>> CompleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var userId = tenantContext.UserId!.Value;
        var attachment = await FindAsync(id, tracked: true, cancellationToken).ConfigureAwait(false);
        if (attachment is null || attachment.CreatedBy != userId)
        {
            return AppError.NotFound();
        }

        if (attachment.IsReady)
        {
            return ToDto(attachment);
        }

        var size = await storage.GetSizeAsync(attachment.StorageKey, cancellationToken).ConfigureAwait(false);
        if (size is null)
        {
            return new AppError(AttachmentErrors.NotUploaded);
        }

        var definition = catalog.Find(attachment.ObjectCode);
        if (size != attachment.Size || (definition is not null && size > definition.EffectiveMaxSizeMb * AttachmentRules.BytesPerMb))
        {
            await storage.DeleteAsync(attachment.StorageKey, cancellationToken).ConfigureAwait(false);
            await RemoveAsync(id, cancellationToken).ConfigureAwait(false);
            return new AppError(AttachmentErrors.SizeMismatch);
        }

        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var current = await db.Attachments.FirstAsync(item => item.Id == id, token).ConfigureAwait(false);
                current.MarkReady(size.Value, timeProvider.GetUtcNow());
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                attachment = current;
                return 0;
            },
            cancellationToken).ConfigureAwait(false);
        return ToDto(attachment);
    }

    public async Task<Result<AttachmentDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await FindViewableAsync(id, cancellationToken).ConfigureAwait(false);
        return found.IsFailure ? found.Error : ToDto(found.Value);
    }

    public async Task<Result<DownloadUrlDto>> GetDownloadUrlAsync(Guid id, bool inline, CancellationToken cancellationToken)
    {
        var found = await FindViewableAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var attachment = found.Value;
        if (!attachment.IsReady)
        {
            return AppError.NotFound();
        }

        // 只有图片可内联预览，其余一律作为附件下载
        var url = storage.CreateDownloadUrl(attachment.StorageKey, attachment.FileName, attachment.ContentType, inline && AttachmentRules.IsImage(attachment.Extension), DownloadLifetime);
        return new DownloadUrlDto { Url = url, ExpiresAt = timeProvider.GetUtcNow() + DownloadLifetime };
    }

    /// <summary>删除：申请人且持有对象的上传权限；先删对象再删记录。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var attachment = await FindAsync(id, tracked: false, cancellationToken).ConfigureAwait(false);
        if (attachment is null || attachment.CreatedBy != tenantContext.UserId)
        {
            return AppError.NotFound();
        }

        if (catalog.Find(attachment.ObjectCode) is { } definition && !await HasAsync(definition.ManagePermission, cancellationToken).ConfigureAwait(false))
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        await storage.DeleteAsync(attachment.StorageKey, cancellationToken).ConfigureAwait(false);
        await RemoveAsync(id, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    public async Task<Result> CheckAsync(string objectCode, string fieldKey, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return Result.Ok();
        }

        var distinct = ids.Distinct().ToList();
        if (distinct.Count > MaxIdsPerCheck)
        {
            return AppError.Validation(FieldError.Validation(fieldKey, "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxIdsPerCheck }));
        }

        var found = await db.ExecuteInTransactionAsync(
            token => db.Attachments.AsNoTracking()
                .Where(item => distinct.Contains(item.Id) && item.ObjectCode == objectCode && item.Status == Attachment.StatusReady)
                .Select(item => item.Id)
                .ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        return found.Count == distinct.Count ? Result.Ok() : AppError.Validation(FieldError.Validation(fieldKey, "validation.reference_invalid"));
    }

    public async Task<IReadOnlyDictionary<Guid, AttachmentInfo>> GetInfosAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, AttachmentInfo>();
        }

        var distinct = ids.Distinct().ToList();
        var items = await db.ExecuteInTransactionAsync(
            token => db.Attachments.AsNoTracking().Where(item => distinct.Contains(item.Id) && item.Status == Attachment.StatusReady).ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        return items.ToDictionary(item => item.Id, item => new AttachmentInfo(item.Id, item.ObjectCode, item.FileName, item.ContentType, item.Size, AttachmentRules.IsImage(item.Extension)));
    }

    /// <summary>别的租户的附件由 RLS 与全局过滤器挡掉，当作不存在；对象的查看权限在这里检查。</summary>
    private async Task<Result<Attachment>> FindViewableAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var attachment = await FindAsync(id, tracked: false, cancellationToken).ConfigureAwait(false);
        if (attachment is null)
        {
            return AppError.NotFound();
        }

        if (catalog.Find(attachment.ObjectCode) is { } definition && !await HasAsync(definition.ViewPermission, cancellationToken).ConfigureAwait(false))
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        return attachment;
    }

    private Task<Attachment?> FindAsync(Guid id, bool tracked, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(
            token => (tracked ? db.Attachments : db.Attachments.AsNoTracking()).FirstOrDefaultAsync(item => item.Id == id, token),
            cancellationToken);

    private Task<int> RemoveAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(
            async token =>
            {
                var current = await db.Attachments.FirstOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
                if (current is not null)
                {
                    db.Attachments.Remove(current);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }

                return 0;
            },
            cancellationToken);

    /// <summary>没有装配权限内核（最小宿主、测试）时不设限，与列表视图、字段权限一致。</summary>
    private async Task<bool> HasAsync(string permission, CancellationToken cancellationToken) =>
        services.GetService<IPermissionService>() is not { } permissions
        || (await permissions.GetAsync(cancellationToken).ConfigureAwait(false)).Has(permission);

    private AppError? RequireUser() =>
        tenantContext is { IsResolved: true, UserId: not null } ? null : new AppError(AuthErrors.SessionExpired);

    private static AttachmentDto ToDto(Attachment attachment) => new()
    {
        Id = attachment.Id,
        ObjectCode = attachment.ObjectCode,
        FileName = attachment.FileName,
        ContentType = attachment.ContentType,
        Size = attachment.Size,
        IsImage = AttachmentRules.IsImage(attachment.Extension),
        IsReady = attachment.IsReady,
        CreatedAt = attachment.CreatedAt,
    };
}
