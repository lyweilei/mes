namespace BuildingBlocks.Errors;

/// <summary>
/// 一次可预期的业务失败（docs/standards/01 §7）：错误码 + 文案占位符参数 + 字段级错误 + 面向开发的细节。
/// 由 <see cref="Result"/> / <see cref="Result{T}"/> 携带，内核 Web 层统一转成 ProblemDetails（04 §2）。
/// </summary>
public sealed record AppError
{
    private static readonly IReadOnlyDictionary<string, object?> _noArgs = new Dictionary<string, object?>(StringComparer.Ordinal);

    public AppError(ErrorCode code, IReadOnlyDictionary<string, object?>? args = null, IReadOnlyList<FieldError>? fieldErrors = null, string? detail = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        Code = code;
        Args = args ?? _noArgs;
        FieldErrors = fieldErrors ?? [];
        Detail = detail;
    }

    public ErrorCode Code { get; }

    /// <summary>文案占位符参数（docs/standards/05 §3），值由调用方格式化好。</summary>
    public IReadOnlyDictionary<string, object?> Args { get; }

    /// <summary>字段级错误（表单校验），可为空。</summary>
    public IReadOnlyList<FieldError> FieldErrors { get; }

    /// <summary>面向开发的细节，会出现在响应的 <c>detail</c> 中：不得包含手机号、令牌、SQL 等敏感信息。</summary>
    public string? Detail { get; }

    /// <summary>字段校验失败：外层错误码固定为 <see cref="CommonErrors.ValidationFailed"/>，具体原因放在字段错误中（04 §6）。</summary>
    public static AppError Validation(params IReadOnlyList<FieldError> fieldErrors)
    {
        ArgumentNullException.ThrowIfNull(fieldErrors);
        if (fieldErrors.Count == 0)
        {
            throw new ArgumentException("校验失败至少要有一个字段错误。", nameof(fieldErrors));
        }

        return new AppError(CommonErrors.ValidationFailed, fieldErrors: fieldErrors);
    }

    /// <summary>资源不存在（含属于其他租户的资源，不区分以免泄露存在性）。</summary>
    public static AppError NotFound(string? detail = null) => new(CommonErrors.NotFound, detail: detail);

    public static implicit operator AppError(ErrorCode code) => new(code);
}

/// <summary>
/// 字段级错误（docs/standards/04 §2 <c>errors[]</c>）。通用校验用 <c>validation.*</c> 作为错误码与资源键（ADR 0004 #2），
/// 业务类字段错误用错误码，资源键为 <c>error.&lt;code&gt;</c>。
/// </summary>
/// <param name="Field">字段路径，如 <c>lines[3].childMaterialId</c>。</param>
/// <param name="Code">错误码或校验规则键。</param>
/// <param name="MessageKey">资源键。</param>
/// <param name="Args">文案占位符参数；没有时为 <see langword="null"/>。</param>
public sealed record FieldError(string Field, string Code, string MessageKey, IReadOnlyDictionary<string, object?>? Args = null)
{
    /// <summary>通用校验错误，如 <c>validation.required</c>、<c>validation.max_length</c>。</summary>
    public static FieldError Validation(string field, string validationKey, IReadOnlyDictionary<string, object?>? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        ArgumentException.ThrowIfNullOrWhiteSpace(validationKey);
        if (!validationKey.StartsWith("validation.", StringComparison.Ordinal))
        {
            throw new ArgumentException($"通用校验键必须以 validation. 开头：{validationKey}", nameof(validationKey));
        }

        return new FieldError(field, validationKey, validationKey, args);
    }

    /// <summary>业务类字段错误，如 <c>basedata.bom.circular_reference</c>。</summary>
    public static FieldError FromCode(string field, ErrorCode code, IReadOnlyDictionary<string, object?>? args = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        ArgumentNullException.ThrowIfNull(code);
        return new FieldError(field, code.Code, code.MessageKey, args);
    }
}
