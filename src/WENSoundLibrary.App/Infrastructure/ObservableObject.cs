using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>手写 INotifyPropertyChanged 基类（不引第三方 MVVM 框架）。</summary>
public class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>把跨线程回调封送回 UI 线程（播放引擎事件封送用）。</summary>
    protected static void RunOnUi(Dispatcher dispatcher, Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.Invoke(action);
    }
}
