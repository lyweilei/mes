using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Attachments;
using Platform.Kernel.Data;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 营业执照文件（运营后台开通租户时可选上传）。租户尚未建立，附件内核（按租户的附件服务）用不上，所以直接写对象存储平台层前缀下；
/// 对象键 <c>platform/tenant-license/{随机ID}/{文件名}</c> 不含租户数据，下载走短时预签名地址。
/// </summary>
[PlatformOperation]
internal sealed class BusinessLicenseStore(SystemDbContext db, IObjectStorage storage)
{
    public const string KeyPrefix = "platform/tenant-license/";
    public const long MaxSizeBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan _downloadLifetime = TimeSpan.FromMinutes(5);

    private static readonly Dictionary<string, string> _contentTypes = new(StringComparer.Ordinal)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".pdf"] = "application/pdf",
    };

    public static bool IsLicenseKey(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal) && key.Length <= 300 && !key.Contains("..", StringComparison.Ordinal);

    public async Task<Result<BusinessLicenseUploaded>> UploadAsync(string? fileName, long length, Stream content, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (name.Length is 0 or > 150 || length is <= 0 or > MaxSizeBytes || !_contentTypes.TryGetValue(extension, out var contentType))
        {
            return TenantErrors.LicenseFileInvalid;
        }

        var key = $"{KeyPrefix}{Guid.CreateVersion7():N}/{Guid.CreateVersion7():N}{extension}";
        await storage.PutAsync(key, content, contentType, cancellationToken).ConfigureAwait(false);
        return new BusinessLicenseUploaded(key, name);
    }

    public async Task<Result<BusinessLicenseLink>> GetLinkAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var license = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new { tenant.BusinessLicenseKey, tenant.BusinessLicenseName })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (license?.BusinessLicenseKey is not { } key || license.BusinessLicenseName is not { } fileName)
        {
            return AppError.NotFound();
        }

        var contentType = _contentTypes.GetValueOrDefault(Path.GetExtension(key), "application/octet-stream");
        return new BusinessLicenseLink(storage.CreateDownloadUrl(key, fileName, contentType, preview: false, _downloadLifetime), fileName);
    }
}
