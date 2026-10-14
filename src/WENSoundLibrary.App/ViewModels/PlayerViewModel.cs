using System.Windows;
using System.Windows.Threading;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Playback;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>
/// 试听栏 VM：持有唯一 IPlaybackEngine；引擎事件全部经 Dispatcher 封送。
/// 播放/暂停/停止/上曲/下一曲/拖动/音量/波形（异步构建，失败仅提示不崩）。
/// </summary>
public sealed class PlayerViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly FileListViewModel _list;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _waveCts;
    private bool _dragging;

    public PlayerViewModel(AppHost host, FileListViewModel list)
    {
        _host = host;
        _list = list;
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        Engine = host.Player;
        Volume = 80;
        Engine.StateChanged += OnStateChanged;
        Engine.PositionChanged += OnPositionChanged;
        Engine.Error += OnError;
        Engine.Loaded += OnLoaded;

        PlayPauseCommand = new RelayCommand(TogglePlayPause);
        StopCommand = new RelayCommand(Stop);
        PreviousCommand = new RelayCommand(Previous);
        NextCommand = new RelayCommand(Next);
    }

    public IPlaybackEngine Engine { get; }

    public event EventHandler<string>? StatusMessage;

    private double _position;

    /// <summary>播放位置（秒，Slider 绑定；拖动期间只进不出）。</summary>
    public double Position
    {
        get => _position;
        set
        {
            if (SetProperty(ref _position, value) && _dragging)
            {
                PositionText = Converters.MsToTimeTextConverter.Format((long)(value * 1000));
            }
        }
    }

    private double _duration;

    public double Duration
    {
        get => _duration;
        private set
        {
            if (SetProperty(ref _duration, value))
            {
                DurationText = Converters.MsToTimeTextConverter.Format((long)(value * 1000));
                OnPropertyChanged(nameof(Maximum));
            }
        }
    }

    public double Maximum => Duration;

    public string PositionText { get; private set; } = "--:--";
    public string DurationText { get; private set; } = "--:--";

    private int _volume;

    public int Volume
    {
        get => _volume;
        set
        {
            if (SetProperty(ref _volume, value))
            {
                try
                {
                    Engine.Volume = Math.Clamp(value / 100d, 0d, 1d);
                }
                catch (Exception ex)
                {
                    AppReports.Report(ex, "音量设置失败");
                }
            }
        }
    }

    public string StateText { get; private set; } = "已停止";

    private string _currentFileName = "未选择文件";

    public string CurrentFileName
    {
        get => _currentFileName;
        private set => SetProperty(ref _currentFileName, value);
    }

    public bool CanPlayPause { get; private set; }

    public Core.Playback.WaveformData? Waveform { get; private set; }

    public event EventHandler<Core.Playback.WaveformData?>? WaveformChanged;

    public RelayCommand PlayPauseCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }

    /// <summary>加载并自动播放（双击试听 / Enter / 空格初始化）。</summary>
    public async Task AuditionAsync(string path, string fileName, CancellationToken ct = default)
    {
        CurrentFileName = fileName;
        try
        {
            await Engine.LoadAsync(path, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, $"无法加载：{fileName}");
            return;
        }

        try
        {
            Engine.Play();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, $"无法播放：{fileName}");
        }

        await BuildWaveformAsync(path);
    }

    private async Task BuildWaveformAsync(string path)
    {
        _waveCts?.Cancel();
        _waveCts?.Dispose();
        _waveCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _waveCts.Token;

        try
        {
            var data = await _host.Waveforms.BuildAsync(path, 480, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            Waveform = data;
            OnPropertyChanged(nameof(Waveform));
            WaveformChanged?.Invoke(this, data);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // 波形构建失败：仅提示，播放继续（保底显示时长文本）。
            StatusMessage?.Invoke(this, $"波形不可用（{Path_GetFileName(path)}）：{ex.Message}");
            Waveform = null;
            OnPropertyChanged(nameof(Waveform));
            WaveformChanged?.Invoke(this, null);
        }
    }

    private static string Path_GetFileName(string path) => System.IO.Path.GetFileName(path);

    private void TogglePlayPause()
    {
        try
        {
            if (Engine.State == PlaybackState.Playing)
            {
                Engine.Pause();
            }
            else
            {
                Engine.Play();
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "播放/暂停失败");
        }
    }

    private void Stop()
    {
        try
        {
            Engine.Stop();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "停止失败");
        }
    }

    private void Previous()
    {
        var index = CurrentIndex();
        if (index > 0)
        {
            index--;
        }
        else
        {
            index = 0;
        }

        ActivateRowAt(index);
    }

    private void Next()
    {
        var index = CurrentIndex();
        index = index < _list.Items.Count - 1 ? index + 1 : 0;
        ActivateRowAt(index);
    }

    private int CurrentIndex()
    {
        var selected = _list.SelectedItem;
        if (selected is null)
        {
            return 0;
        }

        for (var i = 0; i < _list.Items.Count; i++)
        {
            if (string.Equals(_list.Items[i].Id, selected.Id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    private void ActivateRowAt(int index)
    {
        if (index < 0 || index >= _list.Items.Count)
        {
            return;
        }

        var row = _list.Items[index];
        _list.Activate(row);
    }

    public void BeginDrag() => _dragging = true;

    public void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        try
        {
            Engine.Position = TimeSpan.FromSeconds(Position);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "拖动定位失败");
        }
    }

    // ---- 引擎事件（全部经 Dispatcher 封送） ----

    private void OnStateChanged(object? sender, PlaybackState state)
    {
        Dispatch(() =>
        {
            StateText = state switch
            {
                PlaybackState.Playing => "播放中",
                PlaybackState.Paused => "已暂停",
                PlaybackState.Loading => "加载中",
                PlaybackState.Error => "错误",
                _ => "已停止",
            };
            CanPlayPause = state is not (PlaybackState.Loading or PlaybackState.Error);
            OnPropertyChanged(nameof(CanPlayPause));
        });
    }

    private void OnPositionChanged(object? sender, TimeSpan position)
    {
        Dispatch(() =>
        {
            if (_dragging)
            {
                return;
            }

            var seconds = position.TotalSeconds;
            _position = seconds;
            OnPropertyChanged(nameof(Position));
            PositionText = Converters.MsToTimeTextConverter.Format((long)position.TotalMilliseconds);
            OnPropertyChanged(nameof(PositionText));
        });
    }

    private void OnLoaded(object? sender, TimeSpan duration)
    {
        Dispatch(() =>
        {
            Duration = duration.TotalSeconds;
            _position = 0;
            OnPropertyChanged(nameof(Position));
        });
    }

    private void OnError(object? sender, PlaybackError error)
    {
        Dispatch(() =>
        {
            StatusMessage?.Invoke(this, $"播放错误（{System.IO.Path.GetFileName(error.Path)}）：{error.Message}");
            AppReports.Report(error.Message);
        });
    }

    private void Dispatch(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _dispatcher.Invoke(action);
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _waveCts?.Dispose();
        _lifetime.Dispose();
    }
}
