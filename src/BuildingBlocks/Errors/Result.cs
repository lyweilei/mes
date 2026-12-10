namespace BuildingBlocks.Errors;

/// <summary>没有返回值的用例结果：成功，或携带 <see cref="AppError"/> 的失败（docs/standards/01 §7）。</summary>
/// <remarks>通常靠隐式转换构造：<c>return CommonErrors.NotFound;</c>、<c>return Result.Ok();</c>、<c>return dto;</c>。</remarks>
public readonly record struct Result
{
    private readonly AppError? _error;

    private Result(AppError? error) => _error = error;

    public bool IsSuccess => _error is null;

    public bool IsFailure => !IsSuccess;

    /// <summary>失败原因；成功时访问抛出异常。</summary>
    public AppError Error => _error ?? throw new InvalidOperationException("成功的结果没有错误。");

    public static Result Ok() => default;

    public static Result<T> Ok<T>(T value) => Result<T>.FromValue(value);

    public static Result Fail(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<T> Fail<T>(AppError error) => Result<T>.FromError(error);

    public static implicit operator Result(AppError error) => Fail(error);

    public static implicit operator Result(ErrorCode code) => Fail(code);
}

/// <summary>带返回值的用例结果：成功时有 <see cref="Value"/>，失败时有 <see cref="Error"/>。</summary>
public readonly record struct Result<T>
{
    private readonly T? _value;
    private readonly AppError? _error;

    private Result(T? value, AppError? error)
    {
        _value = value;
        _error = error;
    }

    public bool IsSuccess => _error is null;

    public bool IsFailure => !IsSuccess;

    /// <summary>成功的值；失败时访问抛出异常。</summary>
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException($"失败的结果没有值（{_error!.Code}）。"); // 成功时 FromValue 保证有值

    /// <summary>失败原因；成功时访问抛出异常。</summary>
    public AppError Error => _error ?? throw new InvalidOperationException("成功的结果没有错误。");

    public static implicit operator Result<T>(T value) => FromValue(value);

    public static implicit operator Result<T>(AppError error) => FromError(error);

    public static implicit operator Result<T>(ErrorCode code) => FromError(code);

    internal static Result<T> FromValue(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new Result<T>(value, null);
    }

    internal static Result<T> FromError(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(default, error);
    }
}
