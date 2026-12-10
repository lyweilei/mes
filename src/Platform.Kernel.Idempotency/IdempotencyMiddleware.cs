using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;

namespace Platform.Kernel.Idempotency;

/// <summary>
/// 幂等中间件（方案 §8，ADR 0018）：带 <c>X-Request-Id</c> 的写请求按「租户 + 用户 + 请求标识」去重——
/// 首次执行并保存响应；保留期内的重复请求重放保存的响应（带 <c>Idempotent-Replayed: true</c>）；
/// 仍在处理中返回 409 <c>common.request.duplicated</c>；同一标识用于内容不同的请求返回 422 <c>common.request.id_reused</c>。
/// 必须放在租户上下文中间件之后。
/// </summary>
internal sealed partial class IdempotencyMiddleware(RequestDelegate next, IOptions<IdempotencyOptions> options, ILogger<IdempotencyMiddleware> logger)
{
    private readonly IdempotencyOptions _options = options.Value;

    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext, IIdempotencyStore store)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(store);

        if (!RequestIdempotency.AppliesTo(context) || !context.Request.Headers.TryGetValue(RequestIdempotency.HeaderName, out var values))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (!RequestIdempotency.TryParseRequestId(values, out var requestId))
        {
            await WriteErrorAsync(context, new AppError(
                CommonErrors.RequestInvalid,
                detail: $"{RequestIdempotency.HeaderName} 只能有一个值，且为 1～{RequestIdempotency.MaxRequestIdLength} 个字母、数字、- 或 _")).ConfigureAwait(false);
            return;
        }

        // 未登录（或没有用户）的请求交给端点按 401 处理；没有用户就无法隔离不同用户的请求标识
        if (!tenantContext.IsResolved || tenantContext.UserId is not { } userId)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var key = new IdempotencyKey(userId, requestId);
        var fingerprint = await RequestIdempotency.ComputeFingerprintAsync(context.Request, context.RequestAborted).ConfigureAwait(false);
        var claim = await store.TryClaimAsync(key, fingerprint, context.RequestAborted).ConfigureAwait(false);

        switch (claim)
        {
            case IdempotencyClaim.ReplayClaim replay:
                LogReplayed(logger, requestId);
                await ReplayAsync(context, replay.Response).ConfigureAwait(false);
                return;
            case IdempotencyClaim.InProgressClaim:
                LogInProgress(logger, requestId);
                await WriteErrorAsync(context, new AppError(CommonErrors.RequestDuplicated)).ConfigureAwait(false);
                return;
            case IdempotencyClaim.MismatchClaim:
                LogMismatch(logger, requestId);
                await WriteErrorAsync(context, new AppError(CommonErrors.RequestIdReused)).ConfigureAwait(false);
                return;
        }

        await ExecuteAsync(context, store, key, fingerprint).ConfigureAwait(false);
    }

    private static Task WriteErrorAsync(HttpContext context, AppError error) => error.ToHttpResult().ExecuteAsync(context);

    private static async Task ReplayAsync(HttpContext context, IdempotentResponse response)
    {
        context.Response.StatusCode = response.StatusCode;
        if (response.ContentType is not null)
        {
            context.Response.ContentType = response.ContentType;
        }

        if (response.Location is not null)
        {
            context.Response.Headers.Location = response.Location;
        }

        context.Response.Headers[RequestIdempotency.ReplayedHeaderName] = "true";
        if (!response.Body.IsEmpty)
        {
            context.Response.ContentLength = response.Body.Length;
            await context.Response.Body.WriteAsync(response.Body, context.RequestAborted).ConfigureAwait(false);
        }
    }

    /// <summary>执行请求并保存响应；失败（异常、5xx）或响应过大时放弃占用，让重试重新执行。</summary>
    private async Task ExecuteAsync(HttpContext context, IIdempotencyStore store, IdempotencyKey key, string fingerprint)
    {
        var originalBody = context.Response.Body;
        await using var capture = new ResponseCaptureStream(originalBody, _options.MaxResponseBytes);
        context.Response.Body = capture;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch
        {
            // 结果未知：放弃占用后原样抛出，由全局异常处理返回 500。放弃失败不能掩盖原异常
            await ReleaseQuietlyAsync(store, key, fingerprint).ConfigureAwait(false);
            throw;
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var response = context.Response;
        if (response.StatusCode >= StatusCodes.Status500InternalServerError || capture.Overflowed)
        {
            if (capture.Overflowed)
            {
                LogTooLarge(logger, key.RequestId, _options.MaxResponseBytes);
            }

            await ReleaseQuietlyAsync(store, key, fingerprint).ConfigureAwait(false);
            return;
        }

        // 响应已发出：保存不随客户端断开而取消
        await store.CompleteAsync(
            key,
            fingerprint,
            new IdempotentResponse(response.StatusCode, response.ContentType, response.Headers.Location.FirstOrDefault(), capture.Captured.ToArray()),
            CancellationToken.None).ConfigureAwait(false);
    }

    private async Task ReleaseQuietlyAsync(IIdempotencyStore store, IdempotencyKey key, string fingerprint)
    {
        try
        {
            await store.ReleaseAsync(key, fingerprint, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 放弃占用是尽力而为：失败时占用在租约到期后自动失效，不能掩盖请求本身的结果
            LogReleaseFailed(logger, exception, key.RequestId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "重复请求 {RequestId}：重放已保存的响应")]
    private static partial void LogReplayed(ILogger logger, string requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "重复请求 {RequestId}：前一个请求仍在处理中")]
    private static partial void LogInProgress(ILogger logger, string requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "请求标识 {RequestId} 已用于内容不同的另一个请求")]
    private static partial void LogMismatch(ILogger logger, string requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "请求 {RequestId} 的响应超过 {MaxBytes} 字节，不保存，重复请求将重新执行")]
    private static partial void LogTooLarge(ILogger logger, string requestId, int maxBytes);

    [LoggerMessage(Level = LogLevel.Error, Message = "放弃幂等占用失败，请求 {RequestId} 的重试要等租约到期")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception, string requestId);
}
