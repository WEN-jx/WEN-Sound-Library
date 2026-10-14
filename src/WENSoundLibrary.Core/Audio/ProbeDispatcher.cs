using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// 探测入口按扩展名分派（.wav/.mp3 大小写不敏感；其他扩展名 Format=Other 回退失败，记录原因不崩扫描）。
/// </summary>
public static class ProbeDispatcher
{
    public static ProbeResult ProbeFile(string path, long fileSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        switch (extension)
        {
            case ".wav":
                return new WavProbe().Probe(path, fileSize);
            case ".mp3":
                return new Mp3Probe().Probe(path, fileSize);
            default:
                return ProbeResult.Fail(AudioFormat.Other, $"不支持的音频扩展名 '{extension}'（仅支持 .wav/.mp3）");
        }
    }
}
