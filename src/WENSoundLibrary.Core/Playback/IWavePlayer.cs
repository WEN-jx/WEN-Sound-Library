using NAudio.Wave;

namespace WENSoundLibrary.Core.Playback;

/// <summary>播放停止事件参数：<see cref="Exception"/> 非空表示输出设备/解码错误（UI 转 Error 事件）。</summary>
internal sealed record PlaybackStoppedEventArgs(Exception? Exception);

/// <summary>
/// 声卡输出抽象（对应 NAudio WaveOutEvent）。引擎只依赖本接口，测试用 FakeWavePlayer 驱动，
/// 不在 CI 实例化真实声卡（施工单：可测试性设计）。
/// </summary>
internal interface IWavePlayer : IDisposable
{
    /// <summary>音量 0..1（引擎已钳制）。</summary>
    float Volume { get; set; }

    void Init(IWaveProvider waveProvider);
    void Play();
    void Pause();
    void Stop();

    /// <summary>播放结束或输出故障时触发；可能在任意线程。</summary>
    event EventHandler<PlaybackStoppedEventArgs>? PlaybackStopped;
}

/// <summary>默认 <see cref="IWavePlayer"/> 实现：封装 NAudio WaveOutEvent（默认输出设备）。</summary>
internal sealed class WaveOutEventPlayer : IWavePlayer
{
    private readonly WaveOutEvent _inner = new();
    private readonly EventHandler<StoppedEventArgs> _forward;

    public WaveOutEventPlayer()
    {
        _forward = (_, e) => PlaybackStopped?.Invoke(this, new PlaybackStoppedEventArgs(e.Exception));
        _inner.PlaybackStopped += _forward;
    }

    public float Volume
    {
        get => _inner.Volume;
        set => _inner.Volume = Math.Clamp(value, 0f, 1f);
    }

    public event EventHandler<PlaybackStoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider) => _inner.Init(waveProvider);

    public void Play() => _inner.Play();

    public void Pause() => _inner.Pause();

    public void Stop() => _inner.Stop();

    public void Dispose()
    {
        _inner.PlaybackStopped -= _forward;
        _inner.Dispose();
    }
}
