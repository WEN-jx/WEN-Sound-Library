using System.Windows.Input;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>全局错误上报出口：StatusBar 订阅，任何命令异常都必须可见（禁止静默）。</summary>
public static class AppReports
{
    private static Action<string>? _sink;

    public static void Bind(Action<string> sink) => _sink = sink;

    public static void Report(string message)
    {
        if (_sink is null)
        {
            System.Diagnostics.Debug.WriteLine($"[AppReports] {message}");
            return;
        }

        try { _sink(message); }
        catch { /* 上报失败不得二次抛出 */ }
    }

    public static void Report(Exception ex, string context) => Report($"{context}：{ex.Message}");
}

/// <summary>ICommand 实现：同步委托 + 异步委托两态；异步异常经 AppReports 上报。</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action? _execute;
    private readonly Func<Task>? _executeAsync;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public RelayCommand(Func<Task> executeAsync, Func<bool>? canExecute = null)
    {
        _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public async void Execute(object? parameter)
    {
        try
        {
            if (_executeAsync is not null)
            {
                await _executeAsync();
            }
            else
            {
                _execute?.Invoke();
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "命令执行失败");
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
