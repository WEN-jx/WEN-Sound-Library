using WENSoundLibrary.Core.Playback;
using WENSoundLibrary.Core.Tests.Playback.Utilities;

namespace WENSoundLibrary.Core.Tests.Playback;

/// <summary>
/// NAudioPlaybackEngine 状态机/契约测试。驱动方式：FakeWavePlayer（无真实声卡）。
/// 所有夹具为合成 WAV（SYNTHETIC DATA）。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class NAudioPlaybackEngineTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "wensl-playback-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _files = new();

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch { /* 临时目录清理失败不影响测试结论 */ }
    }

    private string NewWav(double seconds = 0.5, double frequency = 440.0)
    {
        var path = SyntheticWavFile.Create(_dir, seconds, frequency: frequency);
        _files.Add(path);
        return path;
    }

    private static (NAudioPlaybackEngine Engine, FakeWavePlayer Player) CreateEngine()
    {
        var fake = new FakeWavePlayer();
        return (new NAudioPlaybackEngine(() => fake), fake);
    }

    [Fact]
    public async Task LoadAsync_WithValidWav_RaisesLoadedAndEndsInStoppedState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        var path = NewWav(seconds: 0.5);

        var states = new List<PlaybackState>();
        engine.StateChanged += (_, s) => states.Add(s);
        var loaded = new List<TimeSpan>();
        engine.Loaded += (_, d) => loaded.Add(d);

        await engine.LoadAsync(path, CancellationToken.None);

        Assert.Contains(PlaybackState.Loading, states);
        Assert.Single(loaded);
        ToleranceAssert.Close(TimeSpan.FromSeconds(0.5), loaded[0], 50);
        Assert.Equal(PlaybackState.Stopped, engine.State);
        Assert.Equal(path, engine.LoadedPath);
        Assert.Equal(1, fake.InitCount);
    }

    [Fact]
    public async Task LoadAsync_WithMissingFile_RaisesNonFatalErrorAndEntersErrorState()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        var missing = Path.Combine(_dir, "missing.wav");

        var errors = new List<PlaybackError>();
        engine.Error += (_, e) => errors.Add(e);

        await engine.LoadAsync(missing, CancellationToken.None);

        var error = Assert.Single(errors);
        Assert.False(error.Fatal);
        Assert.Equal(missing, error.Path);
        Assert.Contains(missing, error.Message);
        Assert.Equal(PlaybackState.Error, engine.State);
    }

    [Fact]
    public async Task LoadAsync_AfterError_EngineCanLoadNextFile()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;

        await engine.LoadAsync(Path.Combine(_dir, "missing.wav"), CancellationToken.None);
        Assert.Equal(PlaybackState.Error, engine.State);

        var loaded = new List<TimeSpan>();
        engine.Loaded += (_, d) => loaded.Add(d);
        var path = NewWav();
        await engine.LoadAsync(path, CancellationToken.None);

        Assert.Single(loaded);
        Assert.Equal(PlaybackState.Stopped, engine.State);
        Assert.Equal(path, engine.LoadedPath);
    }

    [Fact]
    public async Task Stop_AfterLoadError_ReturnsToStoppedState()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        await engine.LoadAsync(Path.Combine(_dir, "missing.wav"), CancellationToken.None);
        Assert.Equal(PlaybackState.Error, engine.State);

        engine.Stop();

        Assert.Equal(PlaybackState.Stopped, engine.State);
    }

    [Fact]
    public async Task LoadAsync_WhenSwitchingFile_StopsPreviousPlaybackFirst()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        var first = NewWav();
        var second = NewWav();

        await engine.LoadAsync(first, CancellationToken.None);
        engine.Play();
        Assert.True(fake.IsPlaying);

        await engine.LoadAsync(second, CancellationToken.None);

        // 上一个输出被安全停止并释放，新 player 完成 Init，状态复位 Stopped
        Assert.False(fake.IsPlaying);
        Assert.True(fake.IsDisposed);
        Assert.Equal(2, fake.InitCount);
        Assert.Equal(PlaybackState.Stopped, engine.State);
        Assert.Equal(second, engine.LoadedPath);
    }

    [Fact]
    public async Task Play_AfterLoad_StartsPlayerAndEntersPlayingState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);

        engine.Play();

        Assert.True(fake.IsPlaying);
        Assert.Equal(PlaybackState.Playing, engine.State);
    }

    [Fact]
    public async Task Pause_WhenPlaying_PausesPlayerAndEntersPausedState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);
        engine.Play();

        engine.Pause();

        Assert.True(fake.IsPaused);
        Assert.False(fake.IsPlaying);
        Assert.Equal(PlaybackState.Paused, engine.State);
    }

    [Fact]
    public async Task Stop_WhenPlaying_StopsPlayerResetsPositionAndEntersStoppedState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);
        engine.Play();

        engine.Stop();

        Assert.False(fake.IsPlaying);
        Assert.Equal(PlaybackState.Stopped, engine.State);
        Assert.Equal(TimeSpan.Zero, engine.Position);
        // transport Stop 后文件保持已加载，可再次播放
        engine.Play();
        Assert.Equal(PlaybackState.Playing, engine.State);
    }

    [Fact]
    public async Task Volume_SetOutOfRangeValues_ClampedAndForwardedToPlayer()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);

        engine.Volume = -0.5;
        Assert.Equal(0.0, engine.Volume);
        Assert.Equal(0f, fake.Volume);

        engine.Volume = 1.5;
        Assert.Equal(1.0, engine.Volume);
        Assert.Equal(1f, fake.Volume);

        engine.Volume = 0.3;
        Assert.Equal(0.3, engine.Volume);
        Assert.Equal(0.3f, fake.Volume);
    }

    [Fact]
    public async Task Position_SetWhileLoaded_RaisesPositionChangedImmediatelyOnce()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);

        var target = TimeSpan.FromSeconds(0.2);
        var tcs = new TaskCompletionSource<TimeSpan>();
        var count = 0;
        engine.PositionChanged += (_, p) => { Interlocked.Increment(ref count); tcs.TrySetResult(p); };

        engine.Position = target;

        var raised = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(target, raised);
        Assert.Equal(1, count);
        // 未播放：10Hz 计时器不跑，不应有第二次刷新
        await Task.Delay(150);
        Assert.Equal(1, count);
        ToleranceAssert.Close(target, engine.Position, 20);
    }

    [Fact]
    public async Task Position_SetBeyondDuration_ClampedToDuration()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        await engine.LoadAsync(NewWav(seconds: 0.5), CancellationToken.None);

        engine.Position = TimeSpan.FromSeconds(5);
        ToleranceAssert.Close(TimeSpan.FromSeconds(0.5), engine.Position, 50);
    }

    [Fact]
    public void Play_WithoutLoadedFile_RaisesNonFatalError()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;

        var errors = new List<PlaybackError>();
        engine.Error += (_, e) => errors.Add(e);
        engine.Play();

        var error = Assert.Single(errors);
        Assert.False(error.Fatal);
        Assert.Equal(PlaybackState.Stopped, engine.State); // 引擎仍可用
    }

    [Fact]
    public async Task PlaybackStopped_WithOutputError_RaisesNonFatalErrorAndEntersErrorState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);
        engine.Play();

        var errors = new List<PlaybackError>();
        engine.Error += (_, e) => errors.Add(e);
        fake.RaisePlaybackStopped(new InvalidOperationException("output device lost"));

        var error = Assert.Single(errors);
        Assert.False(error.Fatal);
        Assert.Contains("output device lost", error.Message);
        Assert.Equal(PlaybackState.Error, engine.State);
    }

    [Fact]
    public async Task PlaybackStopped_Naturally_EntersStoppedState()
    {
        var (engine, fake) = CreateEngine();
        using var _ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);
        engine.Play();

        fake.RaisePlaybackStopped(exception: null);

        Assert.Equal(PlaybackState.Stopped, engine.State);
    }

    [Fact]
    public async Task PositionChanged_WhilePlaying_RaisedOnNonCallerThread()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);

        var callerThread = Environment.CurrentManagedThreadId;
        var tcs = new TaskCompletionSource<int>();
        engine.PositionChanged += (_, _) => tcs.TrySetResult(Environment.CurrentManagedThreadId);

        engine.Play();

        var handlerThread = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.NotEqual(callerThread, handlerThread); // 引擎线程抛出，UI 不得假设
    }

    [Fact]
    public async Task PositionChanged_WhilePlaying_TicksAtAboutTenHertz()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        await engine.LoadAsync(NewWav(), CancellationToken.None);

        var count = 0;
        engine.PositionChanged += (_, _) => Interlocked.Increment(ref count);
        engine.Play();
        await Task.Delay(400);
        engine.Pause();

        Assert.InRange(count, 2, 12); // 100ms 节流：~10Hz（含调度抖动）
    }

    [Fact]
    public async Task LoadAsync_WithCanceledToken_ThrowsOperationCanceled()
    {
        var (engine, _) = CreateEngine();
        using var __ = engine;
        var path = NewWav();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => engine.LoadAsync(path, new CancellationToken(canceled: true)));
        Assert.Equal(PlaybackState.Stopped, engine.State);
    }

    [Fact]
    public async Task Dispose_StopsEverythingAndFurtherCallsThrow()
    {
        var (engine, fake) = CreateEngine();
        await engine.LoadAsync(NewWav(), CancellationToken.None);
        engine.Play();

        engine.Dispose();

        Assert.True(fake.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => engine.Play());
    }
}
