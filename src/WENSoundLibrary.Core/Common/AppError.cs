namespace WENSoundLibrary.Core.Common;

/// <summary>
/// 结构化错误（预期失败用返回 Result；编程错误用异常）。
/// <para>Code 为稳定的机器可读标识（如 MIGRATION_CHECKSUM_MISMATCH），Message 面向用户/日志，
/// Detail 可选携带排查细节（SQL、路径、版本号等）。</para>
/// <para>继承自 <see cref="Exception"/>：迁移校验等基础设施失败可直接 <c>throw</c>；
/// 同时继续用于 <see cref="Result{T}"/> 的预期失败返回。</para>
/// </summary>
public sealed class AppError : Exception
{
    public AppError(string code, string message, string? detail = null)
        : base(message)
    {
        Code = code;
        Detail = detail;
    }

    /// <summary>稳定的机器可读错误标识。</summary>
    public string Code { get; }

    /// <summary>排查细节（SQL、路径、版本号等）。</summary>
    public string? Detail { get; }

    public override string ToString() => $"[{Code}] {Message}{(Detail is null ? string.Empty : $" ({Detail})")}";
}
