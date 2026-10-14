using NAudio.Wave;

namespace WENSoundLibrary.Core.Playback;

/// <summary>
/// 波形峰值构建器（开发单 §3.3；渲染与解码分离）。
/// AudioFileReader 流式读全曲，按 width 列聚合 (min,max)；声道平均混音为单值；
/// 分块读取、不全量物化样本。结果按 (path, 文件大小, mtime, width) 做 ≤32 条 LRU 内存缓存。
/// 不可读文件抛出含路径的异常（由调用方转 Error 事件），禁止静默空波形。
/// </summary>
public sealed class WaveformBuilder : IWaveformBuilder
{
    private const int CacheCapacity = 32;
    private const int ReadChunkFrames = 4096;

    private readonly WaveformCache _cache = new(CacheCapacity);

    /// <summary>仅供测试/诊断：当前缓存条目数。</summary>
    internal int CachedEntryCount => _cache.Count;

    public Task<WaveformData> BuildAsync(string path, int width, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "width 必须为正数");
        ct.ThrowIfCancellationRequested(); // 预取消：同步抛出精确的 OperationCanceledException

        return Task.Run(() => Build(path, width, ct), ct);
    }

    private WaveformData Build(string path, int width, CancellationToken ct)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"波形目标文件不存在: {path}", path);

        var info = new FileInfo(path);
        var key = new WaveformKey(path, info.Length, info.LastWriteTimeUtc, width);
        var cached = _cache.Get(key);
        if (cached is not null) return cached; // 命中：不读音频数据

        using var reader = OpenReader(path);
        List<WaveformPeak> peaks;
        try
        {
            peaks = BuildPeaks(reader, width, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"无法读取音频数据: {path} ({ex.Message})", ex);
        }
        var result = new WaveformData(path, reader.TotalTime, reader.WaveFormat.SampleRate, peaks);
        _cache.Add(key, result);
        return result;
    }

    private static AudioFileReader OpenReader(string path)
    {
        try
        {
            return new AudioFileReader(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException($"无法解码音频文件: {path} ({ex.Message})", ex);
        }
    }

    /// <summary>流式分块读取（每块 ReadChunkFrames 帧），按帧序映射到 width 列聚合 min/max。</summary>
    private static List<WaveformPeak> BuildPeaks(AudioFileReader reader, int width, CancellationToken ct)
    {
        var format = reader.WaveFormat;
        var channels = Math.Max(1, format.Channels);
        var blockAlign = format.BlockAlign;

        var mins = new float[width];
        var maxs = new float[width];
        Array.Fill(mins, float.MaxValue);
        Array.Fill(maxs, float.MinValue);

        var buffer = new float[ReadChunkFrames * channels];
        long totalFrames = blockAlign > 0 ? reader.Length / blockAlign : 0;
        if (totalFrames <= 0)
        {
            // 压缩流（如 MP3）Length 可能未就绪：先扫一遍数帧，再回到起点构建。
            totalFrames = CountFrames(reader, buffer, channels, ct);
            reader.Position = 0;
        }

        long frameIndex = 0;
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            var frames = read / channels;
            for (var f = 0; f < frames; f++)
            {
                var offset = f * channels;
                var mixed = 0f;
                for (var c = 0; c < channels; c++) mixed += buffer[offset + c];
                mixed /= channels; // 声道平均混音

                var col = (int)((frameIndex + f) * width / totalFrames);
                if (col < 0) col = 0;
                else if (col >= width) col = width - 1;
                if (mixed < mins[col]) mins[col] = mixed;
                if (mixed > maxs[col]) maxs[col] = mixed;
            }
            frameIndex += frames;
        }

        var peaks = new List<WaveformPeak>(width);
        for (var i = 0; i < width; i++)
        {
            var peak = mins[i] == float.MaxValue
                ? new WaveformPeak(0f, 0f)
                : new WaveformPeak(Math.Clamp(mins[i], -1f, 1f), Math.Clamp(maxs[i], -1f, 1f));
            peaks.Add(peak);
        }
        return peaks;
    }

    private static long CountFrames(AudioFileReader reader, float[] buffer, int channels, CancellationToken ct)
    {
        long frames = 0;
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            frames += read / channels;
        }
        return frames;
    }
}
