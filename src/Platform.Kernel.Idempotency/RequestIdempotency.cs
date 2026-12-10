using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Idempotency;

/// <summary>幂等请求的约定（ADR 0018）：请求头、哪些请求参与、请求标识的格式、请求指纹。</summary>
public static class RequestIdempotency
{
    /// <summary>请求标识头（docs/standards/01 §6、07 §5）：同一次用户操作的重试复用同一个值。</summary>
    public const string HeaderName = "X-Request-Id";

    /// <summary>重放的响应带上此头（值为 <c>true</c>），便于前端与排查区分。</summary>
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    /// <summary>请求标识最长 64 个字符（UUID 36 个）。</summary>
    public const int MaxRequestIdLength = 64;

    private static readonly SearchValues<char> _requestIdChars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>
    /// 请求是否参与幂等处理：写方法（POST / PUT / PATCH / DELETE），命中端点，且端点既未豁免幂等（<see cref="IdempotencyExemptAttribute"/>）
    /// 也不是不访问租户数据的端点（<see cref="TenantIsolationExemptAttribute"/>，如登录链路）。
    /// </summary>
    public static bool AppliesTo(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var method = context.Request.Method;
        if (!HttpMethods.IsPost(method) && !HttpMethods.IsPut(method) && !HttpMethods.IsPatch(method) && !HttpMethods.IsDelete(method))
        {
            return false;
        }

        var metadata = context.GetEndpoint()?.Metadata;
        return metadata is not null
            && metadata.GetMetadata<IdempotencyExemptAttribute>() is null
            && metadata.GetMetadata<TenantIsolationExemptAttribute>() is null;
    }

    /// <summary>请求标识：只能有一个值，1～64 个字母、数字、<c>-</c>、<c>_</c>（UUID 即可）。</summary>
    public static bool TryParseRequestId(StringValues values, out string requestId)
    {
        requestId = string.Empty;
        if (values.Count != 1 || values[0] is not { Length: > 0 and <= MaxRequestIdLength } value || value.AsSpan().ContainsAnyExcept(_requestIdChars))
        {
            return false;
        }

        requestId = value;
        return true;
    }

    /// <summary>
    /// 请求指纹：方法、路径（含查询串）、请求体的 SHA-256（十六进制）。读取后请求体回到起点，端点照常绑定。
    /// </summary>
    public static async Task<string> ComputeFingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{request.Method.ToUpperInvariant()}\n{request.Path}{request.QueryString}\n"));

        request.EnableBuffering();
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        request.Body.Position = 0;
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
