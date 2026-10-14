namespace WENSoundLibrary.Core.Common;

/// <summary>
/// 无返回值的结果包装：预期失败（文件不可读、同步冲突等）以 Result 返回，不抛异常（见 ARCHITECTURE §5.1）。
/// </summary>
public readonly record struct Result(bool IsSuccess, AppError? Error)
{
    public bool IsFailure => !IsSuccess;

    public static Result Ok() => new(true, null);

    public static Result Fail(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(false, error);
    }

    public static Result Fail(string code, string message, string? detail = null)
        => Fail(new AppError(code, message, detail));

    public TOut Match<TOut>(Func<TOut> onSuccess, Func<AppError, TOut> onFailure)
        => IsSuccess ? onSuccess() : onFailure(Error ?? throw new InvalidOperationException("Result failure without error."));
}

/// <summary>
/// 带返回值的结果包装。IsSuccess=true 时 <see cref="Value"/> 非默认值（引用类型非 null）。
/// </summary>
public readonly record struct Result<T>(T? Value, bool IsSuccess, AppError? Error)
{
    public bool IsFailure => !IsSuccess;

    public static Result<T> Ok(T value) => new(value, true, null);

    public static Result<T> Fail(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, false, error);
    }

    public static Result<T> Fail(string code, string message, string? detail = null)
        => Fail(new AppError(code, message, detail));

    public T ValueOrThrow(string? context = null)
    {
        if (IsSuccess)
        {
            return Value!;
        }

        var err = Error ?? new AppError("INVALID_RESULT", "Result is in failure state without error detail.");
        throw new InvalidOperationException(context is null ? err.ToString() : $"{context}: {err}");
    }
}
