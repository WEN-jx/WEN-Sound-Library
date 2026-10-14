using IWavePlayer = WENSoundLibrary.Core.Playback.IWavePlayer;
using NAudio.Wave;
using WENSoundLibrary.Core.Playback;

namespace WENSoundLibrary.Core.Tests.Playback.Utilities;

/// <summary>
/// FakeWavePlayer：不触碰声卡的 IWavePlayer 测试替身（CI 无音频设备）。
/// 提供 RaisePlaybackStopped 供测试驱动"自然结束 / 输出故障"两条路径。
/// </summary>
internal sealed class FakeWavePlayer : IWavePlayer
{
    public IWaveProvider? Provider { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsDisposed { get; private set; }
    public float Volume { get; set; } = 1f;
    public int InitCount { get; private set; }

    public event EventHandler<PlaybackStoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider waveProvider)
    {
        Provider = waveProvider;
        InitCount++;
    }

    public void Play() { IsPlaying = true; IsPaused = false; }

    public void Pause() { IsPlaying = false; IsPaused = true; }

    public void Stop() { IsPlaying = false; IsPaused = false; }

    public void Dispose() => IsDisposed = true;

    /// <summary>模拟 NAudio WaveOutEvent.PlaybackStopped：ex=null 自然结束，否则输出故障。</summary>
    public void RaisePlaybackStopped(Exception? exception = null)
        => PlaybackStopped?.Invoke(this, new PlaybackStoppedEventArgs(exception));
}
