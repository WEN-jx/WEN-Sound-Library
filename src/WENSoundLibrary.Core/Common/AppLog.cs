namespace WENSoundLibrary.Core.Common;

/// <summary>
/// 简单日志抽象。Stage 1 只提供接口与空实现；文件日志
/// （%LOCALAPPDATA%/WEN Sound Library/logs）在 Diagnostics 阶段落地。
/// </summary>
public interface IAppLog
{
    void Debug(string message);

    void Info(string message);

    void Warn(string message, Exception? exception = null);

    void Error(string message, Exception? exception = null);
}

/// <summary>不输出任何内容的日志实现（默认注入，避免各处判空）。</summary>
public sealed class NullAppLog : IAppLog
{
    public static readonly NullAppLog Instance = new();

    private NullAppLog()
    {
    }

    public void Debug(string message)
    {
    }

    public void Info(string message)
    {
    }

    public void Warn(string message, Exception? exception = null)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}
