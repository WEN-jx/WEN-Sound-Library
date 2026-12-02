using System.Text.RegularExpressions;

namespace WENSoundLibrary.Core.Ai;

/// <summary>
/// 文件名信息量判定（V8）：决定「这条素材要不要交给 AI 重新识别」。
///
/// 背景：多数素材的文件名本身就是准确的类别名（「雨声_屋檐」「Door Slam 01」），
/// 再让模型改一遍只会把好名字改坏（YAMNet 对短促音效的误判率高）。
/// 只有通用名——纯编号、序号、无意义缩写（`1234.wav`、`SFX_001`、`Track05`）——
/// 才值得识别。
///
/// 判定目标是「宁可保留，不可乱改」：只要文件名里有一个 2 字以上的中文词
/// 或一个 3 字母以上的英文单词，就认为它已经有语义。
/// </summary>
public static class NameHeuristics
{
    private static readonly Regex CjkWord = new(@"[\u4e00-\u9fff]{2,}", RegexOptions.Compiled);

    private static readonly Regex LatinWord = new(@"[A-Za-z]{3,}", RegexOptions.Compiled);

    private static readonly Regex PureNumber = new(@"^\d+$", RegexOptions.Compiled);

    /// <summary>通用/流程性英文词，本身不构成类别名。</summary>
    private static readonly HashSet<string> LatinStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "sfx", "sfxs", "fx", "sound", "sounds", "audio", "track", "tracks", "file", "files",
        "demo", "copy", "final", "new", "edit", "take", "rec", "record", "recording",
        "untitled", "tmp", "temp", "sample", "samples", "loop", "loops", "part",
    };

    /// <summary>通用/流程性中文词，本身不构成类别名。</summary>
    private static readonly string[] CjkStopWords =
    [
        "未命名", "未命名文件", "音效", "音频", "声音", "素材", "新建", "副本",
        "最终", "录音", "音频文件", "工程", "文件", "片断", "片段",
    ];

    /// <summary>
    /// 文件名（或用户改过的显示名）是否已含可读语义。
    /// true → 保留原名与原分类，不跑模型；false → 通用名，交给 AI 识别。
    /// </summary>
    public static bool HasMeaningfulName(string fileName, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(fileName) && string.IsNullOrWhiteSpace(displayName))
        {
            return false;
        }

        var cleaned = Clean(ChooseSource(fileName, displayName));
        if (cleaned.Length == 0)
        {
            return false;
        }

        return HasCjkWord(cleaned) || HasLatinWord(cleaned);
    }

    /// <summary>展示用：判定为通用名的原因（写进预览表说明）。</summary>
    public static string DescribeName(string fileName, string? displayName = null)
        => HasMeaningfulName(fileName, displayName) ? "已有名称" : "通用名（需识别）";

    private static string ChooseSource(string fileName, string? displayName)
    {
        // 用户手工改过的显示名优先（它比原始文件名更能代表素材内容）。
        if (!string.IsNullOrWhiteSpace(displayName) &&
            !string.Equals(displayName, fileName, StringComparison.OrdinalIgnoreCase))
        {
            return displayName!;
        }

        return fileName;
    }

    private static string Clean(string name)
    {
        var value = name;

        var dot = value.LastIndexOf('.');
        if (dot >= 0 && value.Length - dot <= 6)
        {
            // dot==0 表示整串只有扩展名（如 ".wav"）：没有名字可判，直接视为通用名。
            value = dot == 0 ? string.Empty : value[..dot];
        }

        foreach (var stop in CjkStopWords)
        {
            value = value.Replace(stop, " ", StringComparison.Ordinal);
        }

        // 分隔符统一成空格，便于按词判定。
        value = Regex.Replace(value, @"[_\-\.,·，、&+()\[\]【】（）]+", " ");

        var tokens = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => !PureNumber.IsMatch(t))
            .Where(t => !LatinStopWords.Contains(t));

        return string.Join(' ', tokens);
    }

    private static bool HasCjkWord(string value) => CjkWord.IsMatch(value);

    private static bool HasLatinWord(string value)
        => LatinWord.Matches(value).Any(m => !LatinStopWords.Contains(m.Value));
}
