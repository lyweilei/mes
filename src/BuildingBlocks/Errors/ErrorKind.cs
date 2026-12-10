namespace BuildingBlocks.Errors;

/// <summary>
/// 错误的类别，决定 HTTP 状态码（docs/standards/04 §4）。领域层只表达「哪一类失败」，不依赖 HTTP；映射由内核 Web 层完成。
/// </summary>
public enum ErrorKind
{
    /// <summary>400：请求格式错误、参数缺失或类型不对；表单校验失败。</summary>
    Invalid,

    /// <summary>401：未登录或令牌失效。</summary>
    Unauthorized,

    /// <summary>403：已登录但无权限；租户停用、模块未开通。</summary>
    Forbidden,

    /// <summary>404：资源不存在（含属于其他租户的资源）。</summary>
    NotFound,

    /// <summary>409：并发冲突、重复提交。</summary>
    Conflict,

    /// <summary>422：业务规则不允许。</summary>
    BusinessRule,

    /// <summary>429：限流。</summary>
    RateLimited,

    /// <summary>500：未预期错误。</summary>
    Unexpected,

    /// <summary>503：依赖服务不可用（短信、对象存储等）。</summary>
    Unavailable,
}
