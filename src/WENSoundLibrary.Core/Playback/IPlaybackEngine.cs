namespace WENSoundLibrary.Core.Playback;

public enum PlaybackState { Stopped, Loading, Playing, Paused, Error }

/// <summary>播放错误：引擎内部消化，只通过事件通知 UI（开发单 §3.3：错误文件提示）。</summary>
public sealed record PlaybackError(string Path, string Message, bool Fatal);

public interface IPlaybackEngine : IDisposable
{
    PlaybackState State { get; }
    double Volume { get; set; }
    TimeSpan Position { get; set; }
    TimeSpan Duration { get; }
    string? LoadedPath { get; }

    Task LoadAsync(string path, CancellationToken ct);
    void Play();
    void Pause();
    void Stop();

    event EventHandler<PlaybackState>? StateChanged;
    /// <summary>约 10Hz 的位置回调；在引擎自己的线程抛出，UI 侧需自行封送（不得假设 UI 线程）。</summary>
    event EventHandler<TimeSpan>? PositionChanged;
    event EventHandler<PlaybackError>? Error;
    event EventHandler<TimeSpan>? Loaded;
}

/// <summary>波形峰值数据（按像素列聚合的 min/max，渲染与解码分离）。</summary>
public sealed record WaveformData(string Path, TimeSpan Duration, int SampleRate, IReadOnlyList<WaveformPeak> Peaks);

public sealed record WaveformPeak(float Min, float Max);

public interface IWaveformBuilder
{
    /// <summary>按目标宽度（列数）计算峰值；超大文件流式读取，不全量入内存。</summary>
    Task<WaveformData> BuildAsync(string path, int width, CancellationToken ct);
}
