using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Http;
using Platform.Kernel.Errors;

namespace Platform.Kernel.Web;

/// <summary>错误类别与 HTTP 状态码的双向映射（docs/standards/04 §4）。</summary>
public static class ErrorStatusCodes
{
    /// <summary>错误类别 → HTTP 状态码。</summary>
    public static int ToStatusCode(ErrorKind kind) => kind switch
    {
        ErrorKind.Invalid => StatusCodes.Status400BadRequest,
        ErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.BusinessRule => StatusCodes.Status422UnprocessableEntity,
        ErrorKind.RateLimited => StatusCodes.Status429TooManyRequests,
        ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    /// <summary>
    /// 没有携带错误码的响应（框架返回的 404 / 405、模型绑定失败、网关 502 等）按状态码补一个错误码，
    /// 保证前端拿到的每个错误都有 <c>code</c>。
    /// </summary>
    public static ErrorCode ForStatusCode(int statusCode) => statusCode switch
    {
        StatusCodes.Status401Unauthorized => AuthErrors.SessionExpired,
        StatusCodes.Status403Forbidden => PermErrors.FunctionDenied,
        StatusCodes.Status404NotFound => CommonErrors.NotFound,
        StatusCodes.Status409Conflict => CommonErrors.ConcurrencyConflict,
        StatusCodes.Status429TooManyRequests => CommonErrors.RateLimited,
        StatusCodes.Status502BadGateway or StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout => CommonErrors.DependencyUnavailable,
        >= 400 and < 500 => CommonErrors.RequestInvalid,
        _ => CommonErrors.ServerError,
    };
}
