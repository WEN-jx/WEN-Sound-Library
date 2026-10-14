using NAudio.Wave;

namespace WENSoundLibrary.Core.Playback;

/// <summary>
/// 基于 NAudio 的播放引擎（开发单 §3.3：试听引擎与界面分离，架构 §5 播放契约）。
/// 解码：AudioFileReader（WAV 直读；MP3 走 MediaFoundation，Windows 可用）。
/// 输出：WaveOutEvent（默认设备），经由内部 <see cref="IWavePlayer"/> 抽象（测试用 FakeWavePlayer 驱动）。
/// 错误契约：加载/解码/输出失败绝不向 UI 抛异常——置 State=Error 并发 Error(Fatal=false)，
/// 引擎仍可继续下一个文件；Stop() 后恢复 Stopped。
/// 线程契约：跨线程调用安全；PositionChanged 约 10Hz 且由引擎自己的定时器线程抛出，UI 需自行封送。
/// </summary>
public sealed class NAudioPlaybackEngine : IPlaybackEngine
{
    private const int PositionUpdateIntervalMs = 100; // ~10Hz

    private readonly Func<IWavePlayer> _playerFactory;
    private readonly object _gate = new();

    private IWavePlayer? _player;
    private AudioFileReader? _reader;
    private Timer? _positionTimer;
    private string? _loadedPath;
    private TimeSpan _duration;
    private double _volume = 1.0;
    private int _stateRaw; // PlaybackState 的 int  backing（Volatile.Read 仅支持引用/基本类型）
    private bool _disposed;

    public NAudioPlaybackEngine() : this(static () => new WaveOutEventPlayer())
    {
    }

    /// <summary>测试专用构造：注入 FakeWavePlayer，避免实例化真实声卡。</summary>
    internal NAudioPlaybackEngine(Func<IWavePlayer> playerFactory)
    {
        _playerFactory = playerFactory ?? throw new ArgumentNullException(nameof(playerFactory));
    }

    public PlaybackState State => (PlaybackState)Volatile.Read(ref _stateRaw);

    public string? LoadedPath
    {
        get { lock (_gate) { return _loadedPath; } }
    }

    public TimeSpan Duration
    {
        get { lock (_gate) { return _duration; } }
    }

    public double Volume
    {
        get { lock (_gate) { return _volume; } }
        set
        {
            var clamped = Math.Clamp(value, 0.0, 1.0);
            IWavePlayer? player;
            lock (_gate)
            {
                _volume = clamped;
                player = _player;
            }
            if (player is not null)
            {
                try { player.Volume = (float)clamped; }
                catch (Exception ex) { RaiseError(LoadedPath ?? string.Empty, $"设置音量失败: {ex.Message}", fatal: false); }
            }
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_gate)
            {
                if (_reader is null) return TimeSpan.Zero;
                var t = _reader.CurrentTime;
                if (t < TimeSpan.Zero) return TimeSpan.Zero;
                return t > _duration ? _duration : t;
            }
        }
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            AudioFileReader? reader;
            TimeSpan duration;
            lock (_gate) { reader = _reader; duration = _duration; }
            if (reader is null) return; // 未加载文件：忽略拖动

            var target = value;
            if (target < TimeSpan.Zero) target = TimeSpan.Zero;
            if (target > duration) target = duration;
            try
            {
                reader.CurrentTime = target; // 映射到 reader 样本位置
            }
            catch (Exception ex)
            {
                RaiseError(LoadedPath ?? string.Empty, $"拖动失败: {ex.Message}", fatal: false);
                return;
            }
            // seek 后立即刷新一次位置（不等 10Hz 计时器）
            PositionChanged?.Invoke(this, target);
        }
    }

    public async Task LoadAsync(string path, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        SetState(PlaybackState.Loading);
        ReleasePlayer(); // 切换文件：先安全停止并释放上一个

        AudioFileReader? reader;
        try
        {
            reader = await Task.Run(() => new AudioFileReader(path), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SetState(PlaybackState.Stopped);
            throw;
        }
        catch (Exception ex)
        {
            SetState(PlaybackState.Error);
            RaiseError(path, $"无法加载音频文件「{path}」: {ex.Message}", fatal: false);
            return;
        }

        try
        {
            double volume;
            lock (_gate) { volume = _volume; }
            var player = _playerFactory();
            player.Volume = (float)volume;
            player.Init(reader);
            player.PlaybackStopped += OnPlaybackStopped;

            var duration = reader.TotalTime;
            lock (_gate)
            {
                _player = player;
                _reader = reader;
                _duration = duration;
                _loadedPath = path;
            }
            SetState(PlaybackState.Stopped);
            Loaded?.Invoke(this, duration);
        }
        catch (Exception ex)
        {
            ReleasePlayer();
            SetState(PlaybackState.Error);
            RaiseError(path, $"无法初始化音频输出「{path}」: {ex.Message}", fatal: false);
        }
    }

    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IWavePlayer? player;
        lock (_gate) { player = _player; }
        if (player is null)
        {
            RaiseError(LoadedPath ?? string.Empty, "尚未加载音频文件，无法播放", fatal: false);
            return;
        }
        try
        {
            player.Play();
        }
        catch (Exception ex)
        {
            SetState(PlaybackState.Error);
            RaiseError(LoadedPath ?? string.Empty, $"无法启动播放: {ex.Message}", fatal: false);
            return;
        }
        SetState(PlaybackState.Playing);
        StartPositionTimer();
    }

    public void Pause()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (State != PlaybackState.Playing) return;

        IWavePlayer? player;
        lock (_gate) { player = _player; }
        if (player is not null)
        {
            try { player.Pause(); }
            catch (Exception ex) { RaiseError(LoadedPath ?? string.Empty, $"暂停失败: {ex.Message}", fatal: false); return; }
        }
        StopPositionTimer();
        SetState(PlaybackState.Paused);
    }

    public void Stop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        IWavePlayer? player;
        AudioFileReader? reader;
        lock (_gate) { player = _player; reader = _reader; }
        if (player is not null)
        {
            try { player.Stop(); }
            catch (Exception ex) { RaiseError(LoadedPath ?? string.Empty, $"停止失败: {ex.Message}", fatal: false); }
        }
        StopPositionTimer();
        if (reader is not null)
        {
            try { reader.CurrentTime = TimeSpan.Zero; } // transport Stop：回零，文件保持已加载
            catch (Exception ex) { RaiseError(LoadedPath ?? string.Empty, $"复位失败: {ex.Message}", fatal: false); }
        }
        SetState(PlaybackState.Stopped);
        PositionChanged?.Invoke(this, TimeSpan.Zero);
    }

    public event EventHandler<PlaybackState>? StateChanged;

    /// <summary>约 10Hz；在引擎定时器线程抛出，UI 需自行封送（不得假设 UI 线程）。</summary>
    public event EventHandler<TimeSpan>? PositionChanged;

    public event EventHandler<PlaybackError>? Error;

    public event EventHandler<TimeSpan>? Loaded;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleasePlayer(raisePositionChange: false);
    }

    // ---- 内部机制 ----

    private void OnPlaybackStopped(object? sender, PlaybackStoppedEventArgs e)
    {
        StopPositionTimer();
        if (e.Exception is not null)
        {
            SetState(PlaybackState.Error);
            RaiseError(LoadedPath ?? string.Empty, $"播放中止: {e.Exception.Message}", fatal: false);
            return;
        }
        // 自然播放结束
        if (State == PlaybackState.Playing)
        {
            SetState(PlaybackState.Stopped);
        }
    }

    private void SetState(PlaybackState next)
    {
        EventHandler<PlaybackState>? handler;
        lock (_gate)
        {
            Volatile.Write(ref _stateRaw, (int)next);
            handler = StateChanged;
        }
        handler?.Invoke(this, next);
    }

    private void RaiseError(string path, string message, bool fatal)
        => Error?.Invoke(this, new PlaybackError(path, message, fatal));

    /// <summary>完整释放上一个文件/输出（LoadAsync 切换、Dispose 时调用）。</summary>
    private void ReleasePlayer(bool raisePositionChange = true)
    {
        IWavePlayer? player;
        AudioFileReader? reader;
        Timer? timer;
        lock (_gate)
        {
            player = _player;
            reader = _reader;
            timer = _positionTimer;
            _player = null;
            _reader = null;
            _positionTimer = null;
            _loadedPath = null;
            _duration = TimeSpan.Zero;
        }
        if (player is not null)
        {
            try { player.PlaybackStopped -= OnPlaybackStopped; } catch { }
            try { player.Stop(); } catch { }
            player.Dispose();
        }
        reader?.Dispose();
        timer?.Dispose();
        if (raisePositionChange) PositionChanged?.Invoke(this, TimeSpan.Zero);
    }

    private void StartPositionTimer()
    {
        lock (_gate)
        {
            if (_disposed || _positionTimer is not null) return;
            _positionTimer = new Timer(
                static state => ((NAudioPlaybackEngine)state!).OnPositionTick(),
                this,
                TimeSpan.FromMilliseconds(PositionUpdateIntervalMs),
                TimeSpan.FromMilliseconds(PositionUpdateIntervalMs));
        }
    }

    private void StopPositionTimer()
    {
        Timer? timer;
        lock (_gate)
        {
            timer = _positionTimer;
            _positionTimer = null;
        }
        timer?.Dispose();
    }

    private void OnPositionTick()
    {
        try
        {
            if (State != PlaybackState.Playing) return;
            PositionChanged?.Invoke(this, Position);
        }
        catch
        {
            // 计时器回调线程，异常不得逃逸到线程池。
        }
    }
}
