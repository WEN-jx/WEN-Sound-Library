using System.IO;
using WENSoundLibrary.Core.Common;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// 文件日志（ARCHITECTURE §10 Diagnostics）：%LOCALAPPDATA%\WEN Sound Library\logs\app-*.log。
/// 写失败不得影响应用运行（内部吞异常）。
/// </summary>
public sealed class FileLog : IAppLog, IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;

    public FileLog(string logsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);
        Directory.CreateDirectory(logsDirectory);
        var path = Path.Combine(logsDirectory, $"app-{DateTime.Now:yyyyMMdd}.log");

        // FileShare.ReadWrite：允许同机其他进程（第二个实例、日志查看器、诊断工具）
        // 同时读/追加。此前只给 Read，第二个实例一启动就 IOException 弹“初始化失败”。
        _writer = new StreamWriter(File.Open(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            AutoFlush = true,
        };
    }

    public void Debug(string message) => Write("DBG", message, null);

    public void Info(string message) => Write("INF", message, null);

    public void Warn(string message, Exception? exception = null) => Write("WRN", message, exception);

    public void Error(string message, Exception? exception = null) => Write("ERR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (_gate)
            {
                _writer.WriteLine($"{DateTime.Now:HH:mm:ss} [{level}] {message}");
                if (exception is not null)
                {
                    _writer.WriteLine(exception.ToString());
                }
            }
        }
        catch
        {
            // 日志失败不得冒泡到调用方。
        }
    }

    public void Dispose()
    {
        try { _writer.Dispose(); }
        catch { }
    }
}
