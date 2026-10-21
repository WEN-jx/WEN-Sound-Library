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
        SetInPointCommand = new RelayCommand(SetInPoint);
        SetOutPointCommand = new RelayCommand(SetOutPoint);
        ClearSegmentCommand = new RelayCommand(ClearSegment);
        ToggleSegmentLoopCommand = new RelayCommand(ToggleSegmentLoop);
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

    /// <summary>
    /// 定位条上限。未加载素材时 WPF Slider 在 Minimum=Maximum=0 下会把整条轨道画成"已走满"的蓝条，
    /// 看起来像一条无意义的蓝色进度；这里保底为 1，使空态只显示一条暗色空轨。
    /// </summary>
    public double Maximum => Duration > 0 ? Duration : 1;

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

    private bool _hasTrack;

    /// <summary>是否已加载素材（未加载时定位条/波形区进入引导态，而不是显示一条无意义的蓝色空条）。</summary>
    public bool HasTrack
    {
        get => _hasTrack;
        private set
        {
            if (SetProperty(ref _hasTrack, value))
            {
                OnPropertyChanged(nameof(HasNoTrack));
            }
        }
    }

    /// <summary>尚未加载任何素材。</summary>
    public bool HasNoTrack => !_hasTrack;

    public Core.Playback.WaveformData? Waveform { get; private set; }

    public event EventHandler<Core.Playback.WaveformData?>? WaveformChanged;

    public RelayCommand PlayPauseCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand SetInPointCommand { get; }
    public RelayCommand SetOutPointCommand { get; }
    public RelayCommand ClearSegmentCommand { get; }
    public RelayCommand ToggleSegmentLoopCommand { get; }

    // ---- 区间预听（§8：入点/出点/循环）----
    private double? _inPoint;
    private double? _outPoint;
    private bool _segmentLoop;

    /// <summary>入点（秒；null=未设）。</summary>
    public double? InPoint
    {
        get => _inPoint;
        private set
        {
            if (SetProperty(ref _inPoint, value))
            {
                OnPropertyChanged(nameof(HasSegment));
                OnPropertyChanged(nameof(SegmentText));
            }
        }
    }

    /// <summary>出点（秒；null=未设）。</summary>
    public double? OutPoint
    {
        get => _outPoint;
        private set
        {
            if (SetProperty(ref _outPoint, value))
            {
                OnPropertyChanged(nameof(HasSegment));
                OnPropertyChanged(nameof(SegmentText));
            }
        }
    }

    /// <summary>区间循环开关。</summary>
    public bool SegmentLoop
    {
        get => _segmentLoop;
        private set
        {
            if (SetProperty(ref _segmentLoop, value))
            {
                OnPropertyChanged(nameof(SegmentText));
            }
        }
    }

    public bool HasSegment => InPoint.HasValue && OutPoint.HasValue && OutPoint.Value > InPoint.Value;

    public string SegmentText
    {
        get
        {
            var inText = InPoint.HasValue ? Converters.MsToTimeTextConverter.Format((long)(InPoint.Value * 1000)) : "--:--";
            var outText = OutPoint.HasValue ? Converters.MsToTimeTextConverter.Format((long)(OutPoint.Value * 1000)) : "--:--";
            return $"区间 {inText} → {outText}{(SegmentLoop ? "（循环）" : string.Empty)}";
        }
    }

    /// <summary>加载并自动播放（双击试听 / Enter / 空格初始化）。</summary>
    public async Task AuditionAsync(string path, string fileName, CancellationToken ct = default)
    {
        CurrentFileName = fileName;
        InPoint = null;
        OutPoint = null;
        OnPropertyChanged(nameof(SegmentText));
        try
        {
            await Engine.LoadAsync(path, ct);
            HasTrack = true;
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

    // ---- 区间预听 ----

    private void SetInPoint()
    {
        var now = Position;
        if (OutPoint.HasValue && now >= OutPoint.Value)
        {
            InPoint = OutPoint;
            OutPoint = now;
        }
        else
        {
            InPoint = now;
        }

        OnPropertyChanged(nameof(InPoint));
        OnPropertyChanged(nameof(OutPoint));
    }

    /// <summary>按指定秒设入点（波形双击）。无有效时长时忽略。</summary>
    public void SetInAtSeconds(double seconds)
    {
        if (Duration <= 0)
        {
            return;
        }

        InPoint = Math.Clamp(seconds, 0, Duration);
        OnPropertyChanged(nameof(InPoint));
        OnPropertyChanged(nameof(OutPoint));
    }

    /// <summary>按指定秒设出点（波形 Shift+双击）。无有效时长时忽略。</summary>
    public void SetOutAtSeconds(double seconds)
    {
        if (Duration <= 0)
        {
            return;
        }

        OutPoint = Math.Clamp(seconds, 0, Duration);
        OnPropertyChanged(nameof(InPoint));
        OnPropertyChanged(nameof(OutPoint));
    }

    private void SetOutPoint()
    {
        var now = Position;
        if (InPoint.HasValue && now <= InPoint.Value)
        {
            OutPoint = InPoint;
            InPoint = now;
        }
        else
        {
            OutPoint = now;
        }

        OnPropertyChanged(nameof(InPoint));
        OnPropertyChanged(nameof(OutPoint));
    }

    private void ClearSegment()
    {
        InPoint = null;
        OutPoint = null;
        OnPropertyChanged(nameof(InPoint));
        OnPropertyChanged(nameof(OutPoint));
    }

    private void ToggleSegmentLoop() => SegmentLoop = !SegmentLoop;

    /// <summary>播放位置越过出点时：循环则跳回入点，否则暂停（区间预听核心）。</summary>
    private void EnforceSegment(double seconds)
    {
        if (!HasSegment || seconds < OutPoint!.Value)
        {
            return;
        }

        try
        {
            if (SegmentLoop)
            {
                Engine.Position = TimeSpan.FromSeconds(InPoint!.Value);
            }
            else
            {
                Engine.Pause();
                Engine.Position = TimeSpan.FromSeconds(InPoint!.Value);
                StatusMessage?.Invoke(this, $"区间预听完成（{SegmentText}）");
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "区间预听定位失败");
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

    /// <summary>
    /// 点击定位（进度条/波形单击）：跳到指定秒数；<paramref name="playIfPaused"/> 为 true 时
    /// 若当前不是播放中则立即从该位置播放，实现“点到哪就按到哪”。
    /// </summary>
    public void SeekTo(double seconds, bool playIfPaused = false)
    {
        if (!HasTrack || double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            return;
        }

        var target = Math.Clamp(seconds, 0d, Duration > 0 ? Duration : 0d);
        try
        {
            _dragging = false;
            Engine.Position = TimeSpan.FromSeconds(target);
            _position = target;
            OnPropertyChanged(nameof(Position));
            PositionText = Converters.MsToTimeTextConverter.Format((long)(target * 1000));
            OnPropertyChanged(nameof(PositionText));

            if (playIfPaused && Engine.State != PlaybackState.Playing)
            {
                Engine.Play();
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "点击定位失败");
        }
    }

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
            OnPropertyChanged(nameof(StateText));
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
            EnforceSegment(seconds);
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
