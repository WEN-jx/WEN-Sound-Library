using System.Diagnostics;
using System.IO;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>探测到的外部编辑器。</summary>
public sealed record EditorCandidate(string Name, string Path);

/// <summary>
/// 外部音频编辑器探测与启动（V10）。
///
/// 为什么需要：检索只是前半程，听见问题后要能做降噪、修尾音、改长度。
/// 竞品（Soundly / SoundQ）都有"交给编辑器"这一环；我们之前只有"用默认程序打开"，
/// 而系统默认程序往往是播放器，不具备编辑能力。
///
/// 只做"探测 + 启动"，不代理任何编辑能力，也不改写文件——用户在自己熟悉的工具里处理。
/// </summary>
public static class ExternalEditorCatalog
{
    /// <summary>常见专业/免费音频编辑器（按优先级）。路径含通配符，运行时展开。</summary>
    private static readonly (string Name, string RelativePattern)[] Known =
    [
        ("Adobe Audition", @"Adobe\Adobe Audition *\Adobe Audition.exe"),
        // RX 11 起主程序藏在 win64 子目录，且文件名带 iZotope 前缀；旧版在版本目录根下。
        ("iZotope RX", @"iZotope\RX *\win64\iZotope RX * Audio Editor.exe"),
        ("iZotope RX", @"iZotope\RX *\RX * Audio Editor.exe"),
        ("Sound Forge", @"SOUND FORGE\SOUND FORGE Pro *\Sound Forge Pro *.exe"),
        ("Steinberg WaveLab", @"Steinberg\WaveLab *\WaveLab*.exe"),
        ("REAPER", @"REAPER (x64)\reaper.exe"),
        ("Audacity", @"Audacity\Audacity.exe"),
    ];

    /// <summary>
    /// 扫描 Program Files / Program Files (x86) 下的已知编辑器。
    /// 每个候选最多找一个版本（版本号降序，取最新的那个）。
    /// </summary>
    public static IReadOnlyList<EditorCandidate> Detect()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };

        var found = new List<EditorCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, pattern) in Known)
        {
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                var path = ResolveLatest(root, pattern);
                if (path is not null && seen.Add(path))
                {
                    found.Add(new EditorCandidate(name, path));
                    break;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// 展开带通配符的相对路径（可能有多段通配，如 <c>RX *\win64\iZotope RX *.exe</c>），
    /// 返回修改时间最新的那个匹配（装过多个版本时取最新装的那个）。
    /// </summary>
    private static string? ResolveLatest(string root, string pattern)
    {
        try
        {
            var segments = pattern.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Length < 2)
            {
                return null;
            }

            var filePattern = segments[^1];
            var dirs = Expand(root, segments[..^1]);
            return dirs
                .SelectMany(d => Directory.EnumerateFiles(d, filePattern))
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => f.FullName)
                .FirstOrDefault();
        }
        catch
        {
            // 探测失败按"没装"处理，不影响其它候选。
            return null;
        }
    }

    /// <summary>逐段展开目录路径：普通段直接拼，带 * 的段用 EnumerateDirectories 匹配。</summary>
    private static IEnumerable<string> Expand(string current, string[] segments)
    {
        if (segments.Length == 0)
        {
            yield return current;
            yield break;
        }

        var segment = segments[0];
        var rest = segments[1..];
        if (segment.Length == 0)
        {
            foreach (var path in Expand(current, rest))
            {
                yield return path;
            }

            yield break;
        }

        if (segment.Contains('*'))
        {
            if (!Directory.Exists(current))
            {
                yield break;
            }

            foreach (var dir in Directory.EnumerateDirectories(current, segment))
            {
                foreach (var path in Expand(dir, rest))
                {
                    yield return path;
                }
            }

            yield break;
        }

        var next = Path.Combine(current, segment);
        if (Directory.Exists(next))
        {
            foreach (var path in Expand(next, rest))
            {
                yield return path;
            }
        }
    }

    /// <summary>
    /// 用指定编辑器打开文件。编辑器路径为空时返回 false，由调用方决定怎么提示。
    /// 多个文件会依次作为参数传给同一个进程（新版 Audition/RX 会开多个标签页）。
    /// </summary>
    public static bool TryOpen(string? editorPath, IEnumerable<string> files, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(editorPath) || !File.Exists(editorPath))
        {
            error = "尚未指定外部编辑器";
            return false;
        }

        var targets = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (targets.Length == 0)
        {
            error = "文件不存在";
            return false;
        }

        try
        {
            // 逐个启动：一次传几十个文件给编辑器容易把它卡住，也让用户看不清打开了什么。
            foreach (var file in targets)
            {
                Process.Start(new ProcessStartInfo(editorPath)
                {
                    UseShellExecute = false,
                    Arguments = $"\"{file}\"",
                });
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>把候选整理成设置页下拉框用的文案（"Audition · C:\...\Audition.exe"）。</summary>
    public static string Describe(EditorCandidate candidate) => $"{candidate.Name} · {candidate.Path}";
}
