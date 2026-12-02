using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// 探测入口按扩展名分派（大小写不敏感）。
/// 覆盖音效库常见的五类容器：WAV / MP3 / AIFF / FLAC / OGG / MP4(M4A)；
/// 其余扩展名 Format=Other 回退失败，记录原因但不中断扫描。
/// </summary>
public static class ProbeDispatcher
{
    /// <summary>扫描与导入共同认可的音频扩展名（小写，含点）。</summary>
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".wave",
        ".mp3",
        ".aif", ".aiff", ".aifc",
        ".flac",
        ".ogg", ".oga", ".opus",
        ".m4a", ".mp4", ".m4b",
    };

    /// <summary>扩展名是否属于可探测的音频容器（大小写不敏感）。</summary>
    public static bool IsSupported(string path)
        => !string.IsNullOrWhiteSpace(path) && SupportedExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// macOS 在非 HFS 卷上生成的 AppleDouble 资源分叉文件：与音频同扩展名（如 `._Hit.wav`），
    /// 内容是元数据而非音频，遇 RIFF 检查必然失败。扫描入口与计算信息都应把它当非音频跳过。
    /// </summary>
    public static bool IsResourceFork(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith("._", StringComparison.Ordinal);
    }

    public static ProbeResult ProbeFile(string path, long fileSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        switch (extension)
        {
            case ".wav":
            case ".wave":
                return new WavProbe().Probe(path, fileSize);
            case ".mp3":
                return new Mp3Probe().Probe(path, fileSize);
            case ".aif":
            case ".aiff":
            case ".aifc":
                return new AiffProbe().Probe(path, fileSize);
            case ".flac":
                return new FlacProbe().Probe(path, fileSize);
            case ".ogg":
            case ".oga":
            case ".opus":
                return new OggProbe().Probe(path, fileSize);
            case ".m4a":
            case ".mp4":
            case ".m4b":
                return new Mp4Probe().Probe(path, fileSize);
            default:
                return ProbeResult.Fail(AudioFormat.Other,
                    $"不支持的音频扩展名 '{extension}'（支持 .wav/.mp3/.aif/.aiff/.flac/.ogg/.m4a）");
        }
    }
}
