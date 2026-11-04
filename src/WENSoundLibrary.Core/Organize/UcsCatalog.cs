using System.Globalization;
using System.Text;

namespace WENSoundLibrary.Core.Organize;

/// <summary>
/// 常用 UCS 风格分类（节选，不是完整 UCS 官方分类表）。
/// 用途：从文件夹/文件名推断分类，并生成 <c>CAT_Category_Description_Variation</c> 形式的名称。
/// 分类 ID 采用业界常见的 3 字母缩写；未知分类回退到 MIS/SFX，并在 UI 中明确标注。
/// </summary>
public sealed record UcsCategory(
    string CatId,
    string Name,
    string ChineseName,
    IReadOnlyList<string> Keywords)
{
    public string Label => $"{CatId} · {Name}";
}

public static class UcsCatalog
{
    /// <summary>
    /// 常用分类表。关键词同时包含英文与中文，匹配时忽略大小写、分隔符和简单复数。
    /// 这是产品内置的“常用 UCS 风格”分类，不宣称覆盖 UCS 官方全部分类。
    /// </summary>
    public static readonly IReadOnlyList<UcsCategory> All =
    [
        new("AIR", "Air", "空气", ["air", "wind", "breeze", "gust", "atmosphere", "空气", "风"]),
        new("AMB", "Ambience", "环境", ["ambience", "ambient", "atmosphere", "room", "street", "city", "环境", "氛围"]),
        new("ANM", "Animals", "动物", ["animal", "bird", "dog", "cat", "horse", "creature", "monster", "beast", "growl", "roar", "动物", "鸟", "怪物"]),
        new("BLD", "Building", "建筑", ["building", "door", "window", "elevator", "stairs", "room", "house", "castle", "建筑", "门", "窗"]),
        new("COM", "Communications", "通讯", ["phone", "radio", "walkie", "communication", "signal", "beep", "modem", "通讯", "电话", "无线电"]),
        new("CRO", "Crowd", "人群", ["crowd", "people", "applause", "cheer", "festival", "market", "人群", "观众"]),
        new("DES", "Designed", "设计", ["designed", "design", "cinematic", "processed", "sound design", "设计", "合成"]),
        new("DSH", "Destruction", "破坏", ["destruction", "destroy", "break", "crash", "smash", "debris", "collapse", "破坏", "碎裂"]),
        new("ELE", "Electrical", "电气", ["electric", "electricity", "spark", "zap", "hum", "buzz", "power", "energy", "电气", "电", "电流", "能量"]),
        new("EXP", "Explosions", "爆炸", ["explosion", "explode", "blast", "detonation", "boom", "grenade", "bomb", "爆炸", "爆破"]),
        new("FIR", "Fire", "火", ["fire", "flame", "burn", "ember", "torch", "火", "火焰", "燃烧"]),
        new("FOL", "Foley", "拟音", ["foley", "cloth", "footstep", "footsteps", "handling", "prop", "拟音", "脚步"]),
        new("GAM", "Game", "游戏", ["game", "gameplay", "level", "游戏", "关卡"]),
        new("HUM", "Human", "人类", ["human", "voice", "breath", "laugh", "scream", "人", "人类", "呼吸", "笑", "尖叫"]),
        new("IMP", "Impacts", "冲击", ["impact", "hit", "punch", "slam", "thud", "strike", "collision", "冲击", "打击", "碰撞"]),
        new("MAG", "Magic", "魔法", ["magic", "magical", "spell", "wizard", "witch", "sorcery", "enchant", "arcane", "potion", "mana", "buff", "debuff", "魔法", "法术", "巫术", "仙术", "技能"]),
        new("MEC", "Mechanical", "机械", ["mechanical", "machine", "motor", "gear", "engine", "servo", "robot", "机械", "机器", "引擎"]),
        new("MED", "Medical", "医疗", ["medical", "hospital", "heartbeat", "monitor", "surgery", "医疗", "医院", "心跳"]),
        new("MIS", "Miscellaneous", "其他", ["misc", "miscellaneous", "other", "others", "general", "其他", "杂项"]),
        new("MUS", "Music", "音乐", ["music", "musical", "instrument", "melody", "rhythm", "score", "harp", "chime", "glissando", "音乐", "乐器", "旋律"]),
        new("NAT", "Nature", "自然", ["nature", "forest", "tree", "leaf", "foliage", "plant", "grass", "自然", "森林", "树叶", "植被", "植物"]),
        new("OCE", "Ocean", "海洋", ["ocean", "sea", "wave", "surf", "underwater", "submarine", "海洋", "海浪", "水下"]),
        new("OFF", "Office", "办公", ["office", "keyboard", "mouse", "printer", "paper", "pen", "desk", "办公", "键盘", "打印机"]),
        new("SCI", "SciFi", "科幻", ["sci-fi", "scifi", "science fiction", "laser", "spaceship", "alien", "futuristic", "科幻", "激光", "外星"]),
        new("SFX", "Sound", "音效", ["sfx", "sound", "effect", "fx", "音效", "声音"]),
        new("SPT", "Sports", "体育", ["sport", "ball", "stadium", "whistle", "体育", "球", "体育场"]),
        new("TRA", "Transportation", "交通", ["transport", "traffic", "car", "train", "plane", "aircraft", "交通", "汽车", "火车", "飞机"]),
        new("UI", "Interface", "界面", ["ui", "interface", "menu", "button", "click", "hover", "notification", "popup", "error", "success", "界面", "菜单", "按钮", "点击", "提示"]),
        new("VEH", "Vehicles", "车辆", ["vehicle", "car", "truck", "motorcycle", "bicycle", "horn", "车辆", "汽车", "卡车", "摩托"]),
        new("VOX", "Voice", "人声", ["voice", "vocal", "narration", "dialogue", "speech", "人声", "对白", "旁白"]),
        new("WAT", "Water", "水", ["water", "liquid", "splash", "drip", "stream", "river", "bubble", "pour", "水", "液体", "水滴", "流水"]),
        new("WEA", "Weather", "天气", ["weather", "rain", "thunder", "storm", "wind", "snow", "hail", "天气", "雨", "雷", "风暴", "雪"]),
        new("WPN", "Weapons", "武器", ["weapon", "gun", "sword", "knife", "bow", "arrow", "reload", "shot", "武器", "枪", "剑", "刀", "弓", "射击"]),
    ];

    private static readonly Dictionary<string, UcsCategory> ById =
        All.ToDictionary(c => c.CatId, StringComparer.OrdinalIgnoreCase);

    public static UcsCategory? ByCatId(string? catId)
        => !string.IsNullOrWhiteSpace(catId) && ById.TryGetValue(catId.Trim(), out var category)
            ? category
            : null;

    /// <summary>按分类名/中文名匹配内置分类（用于复用用户已有分类）。</summary>
    public static UcsCategory? ByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var normalized = FolderNameNormalizer.NormalizeForComparison(name);
        return All.FirstOrDefault(c =>
            string.Equals(FolderNameNormalizer.NormalizeForComparison(c.Name), normalized, StringComparison.Ordinal) ||
            string.Equals(FolderNameNormalizer.NormalizeForComparison(c.ChineseName), normalized, StringComparison.Ordinal));
    }

    /// <summary>
    /// 从一段文本（通常是文件夹名）推断最可能的分类。
    /// 匹配越具体（分类 ID、名称、多个关键词）得分越高；无命中返回 null。
    /// </summary>
    public static UcsCategory? InferFromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = FolderNameNormalizer.NormalizeForComparison(text);
        var tokens = FolderNameNormalizer.Tokens(normalized);
        if (tokens.Count == 0)
        {
            return null;
        }

        UcsCategory? best = null;
        var bestScore = 0;
        foreach (var category in All)
        {
            var score = 0;
            if (tokens.Contains(category.CatId, StringComparer.OrdinalIgnoreCase))
            {
                score += 4;
            }

            if (tokens.Contains(FolderNameNormalizer.NormalizeForComparison(category.Name), StringComparer.OrdinalIgnoreCase))
            {
                score += 3;
            }

            foreach (var keyword in category.Keywords)
            {
                var k = FolderNameNormalizer.NormalizeForComparison(keyword);
                if (k.Length == 0)
                {
                    continue;
                }

                // 英文按词匹配，中文按包含匹配（中文没有空格分词）。
                if (ContainsCjk(k) ? normalized.Contains(k, StringComparison.Ordinal) : tokens.Contains(k, StringComparer.OrdinalIgnoreCase))
                {
                    score += 2;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = category;
            }
        }

        return bestScore > 0 ? best : null;
    }

    /// <summary>
    /// 从完整路径推断：优先使用最深的文件夹名，逐级向上回退。
    /// 这样 <c>...\Separated Source\Liquid</c> 会得到 WAT，而不是父目录的 DES。
    /// </summary>
    public static UcsCategory? InferFromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var segments = path
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Reverse()
            .ToArray();

        foreach (var segment in segments)
        {
            var category = InferFromText(segment);
            if (category is not null)
            {
                return category;
            }
        }

        return null;
    }

    private static bool ContainsCjk(string value)
        => value.Any(c => c >= 0x2E80 && c <= 0x9FFF);

    /// <summary>把未知分类名安全压缩成 3 字母 ID（仅用于显示，不写入官方分类语义）。</summary>
    public static string MakeFallbackCatId(string? name)
    {
        var ascii = new string((name ?? string.Empty)
            .Where(c => c < 128 && char.IsLetterOrDigit(c))
            .ToArray())
            .ToUpperInvariant();
        if (ascii.Length >= 3)
        {
            return ascii[..3];
        }

        return "USR";
    }

    /// <summary>把分类名转成文件名中的 PascalCase 片段（保留中文）。</summary>
    public static string ToPascalSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Sound";
        }

        var text = value.Trim();
        var builder = new StringBuilder(text.Length);
        var upperNext = true;
        foreach (var ch in text)
        {
            if (ch is '_' or '-' or ' ' or '/' or '\\' or '.')
            {
                upperNext = true;
                continue;
            }

            if (ch < 128 && char.IsLetter(ch))
            {
                builder.Append(upperNext ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
                upperNext = false;
            }
            else
            {
                builder.Append(ch);
                upperNext = false;
            }
        }

        var result = builder.ToString();
        return result.Length == 0 ? "Sound" : result;
    }

    /// <summary>本地化分类标签；未知时回退到传入名称。</summary>
    public static string LabelFor(string? catId, string? fallbackName)
        => ByCatId(catId)?.Label
           ?? (string.IsNullOrWhiteSpace(fallbackName) ? "MIS · Miscellaneous" : $"{catId ?? "USR"} · {fallbackName}");
}

/// <summary>文件夹名归一化、相似度与安全文件名片段工具。</summary>
public static class FolderNameNormalizer
{
    private static readonly HashSet<string> NoiseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "sfx", "sound", "sounds", "audio", "fx", "sample", "samples", "library", "libraries",
        "vol", "volume", "part", "pt", "cd", "disc", "disk", "copy", "final", "new", "wav",
        "音效", "声音", "音频", "素材", "库", "合集", "样本",
    };

    public static string NormalizeForComparison(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        var tokens = builder.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(Singularize)
            .Where(t => t.Length > 0 && !NoiseTokens.Contains(t))
            .ToList();
        return string.Join(' ', tokens);
    }

    public static IReadOnlyList<string> Tokens(string? value)
    {
        var normalized = NormalizeForComparison(value);
        return normalized.Length == 0
            ? Array.Empty<string>()
            : normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>相似度：词集合 Jaccard 与压缩字符串编辑距离的较大值，范围 0..1。</summary>
    public static double Similarity(string? left, string? right)
    {
        var a = NormalizeForComparison(left);
        var b = NormalizeForComparison(right);
        if (a.Length == 0 || b.Length == 0)
        {
            return string.Equals(a, b, StringComparison.Ordinal) ? 1d : 0d;
        }

        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 1d;
        }

        var ta = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var tb = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var intersection = ta.Intersect(tb, StringComparer.Ordinal).Count();
        var union = ta.Union(tb, StringComparer.Ordinal).Count();
        var jaccard = union == 0 ? 0d : intersection / (double)union;

        var compactA = a.Replace(" ", string.Empty, StringComparison.Ordinal);
        var compactB = b.Replace(" ", string.Empty, StringComparison.Ordinal);
        var maxLen = Math.Max(compactA.Length, compactB.Length);
        var distance = Levenshtein(compactA, compactB);
        var editSimilarity = maxLen == 0 ? 1d : 1d - distance / (double)maxLen;
        return Math.Clamp(Math.Max(jaccard, editSimilarity), 0d, 1d);
    }

    public static string ToDisplayName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var raw = value.Normalize(NormalizationForm.FormKC).Trim();
        raw = raw.Replace('_', ' ').Replace('-', ' ');
        var tokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var display = tokens
            .Where(t => !NoiseTokens.Contains(t))
            .Select(t =>
            {
                if (t.Any(char.IsLetter) && t.All(c => !char.IsLetter(c) || char.IsUpper(c)))
                {
                    return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant());
                }

                return t;
            })
            .ToList();
        return display.Count == 0 ? raw : string.Join(' ', display);
    }

    public static string SanitizeFileSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var invalid = Path.GetInvalidFileNameChars().Concat(['?', '*', ':', '/', '\\', '"', '<', '>', '|']).ToHashSet();
        var builder = new StringBuilder(value.Length);
        var lastUnderscore = false;
        foreach (var ch in value.Normalize(NormalizationForm.FormKC))
        {
            if (ch == '\r' || ch == '\n' || ch == '\t')
            {
                continue;
            }

            if (invalid.Contains(ch) || char.IsWhiteSpace(ch) || ch is ',' or '，' or ';' or '；' or '_')
            {
                if (!lastUnderscore && builder.Length > 0)
                {
                    builder.Append('_');
                    lastUnderscore = true;
                }

                continue;
            }

            builder.Append(ch);
            lastUnderscore = false;
        }

        return builder.ToString().Trim('_', '.', '-');
    }

    public static string Singularize(string token)
    {
        if (token.Length <= 3 || ContainsCjk(token))
        {
            return token;
        }

        if (token.EndsWith("ies", StringComparison.Ordinal) && token.Length > 4)
        {
            return token[..^3] + "y";
        }

        if (token.EndsWith("sses", StringComparison.Ordinal) || token.EndsWith("shes", StringComparison.Ordinal) ||
            token.EndsWith("ches", StringComparison.Ordinal) || token.EndsWith("xes", StringComparison.Ordinal))
        {
            return token[..^2];
        }

        if (token.EndsWith("s", StringComparison.Ordinal) &&
            !token.EndsWith("ss", StringComparison.Ordinal) &&
            !token.EndsWith("us", StringComparison.Ordinal) &&
            !token.EndsWith("is", StringComparison.Ordinal))
        {
            return token[..^1];
        }

        return token;
    }

    private static bool ContainsCjk(string value)
        => value.Any(c => c >= 0x2E80 && c <= 0x9FFF);

    private static int Levenshtein(string a, string b)
    {
        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}

/// <summary>UCS 风格文件名生成（CAT_Category_Description_Variation）。</summary>
public static class UcsNaming
{
    /// <summary>从原始文件名/显示名生成描述部分；自动去掉文件夹名前缀和 xN 重复次数。</summary>
    public static string BuildDescription(string? originalName, string? folderName, out int? suffixVariation)
    {
        suffixVariation = null;
        if (string.IsNullOrWhiteSpace(originalName))
        {
            return "Sound";
        }

        var text = Path.GetFileNameWithoutExtension(originalName.Normalize(NormalizationForm.FormKC)).Trim();
        if (!string.IsNullOrWhiteSpace(folderName))
        {
            var folder = Path.GetFileName(folderName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(folder))
            {
                if (text.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                {
                    text = text[folder.Length..];
                }
                else
                {
                    var normalizedText = FolderNameNormalizer.NormalizeForComparison(text);
                    var normalizedFolder = FolderNameNormalizer.NormalizeForComparison(folder);
                    if (normalizedFolder.Length > 0 && normalizedText.StartsWith(normalizedFolder, StringComparison.Ordinal))
                    {
                        text = normalizedText[normalizedFolder.Length..];
                    }
                }
            }
        }

        // 去掉括号内容（版本/来源/备注），保留主描述。
        text = System.Text.RegularExpressions.Regex.Replace(text, @"[\(\[{（【].*?[\)\]}）】]", " ");
        // x3 / x10 表示该文件内含多个变体；把它提取为 variation，避免描述噪音。
        var suffix = System.Text.RegularExpressions.Regex.Match(
            text, @"(?:^|[\s_,;，；-])[xX](\d{1,2})\s*$");
        if (suffix.Success && int.TryParse(suffix.Groups[1].Value, out var n) && n is >= 1 and <= 99)
        {
            suffixVariation = n;
            text = text[..suffix.Index];
        }
        else
        {
            // 普通结尾序号（例如 "Drip 01"）也作为 variation，避免生成 "..._01_01"。
            var numeric = System.Text.RegularExpressions.Regex.Match(
                text, @"(?:^|[\s_,;，；-])(\d{1,2})\s*$");
            if (numeric.Success && int.TryParse(numeric.Groups[1].Value, out var number) && number is >= 1 and <= 99)
            {
                suffixVariation = number;
                text = text[..numeric.Index];
            }
        }

        text = text.Replace('_', ' ').Replace('-', ' ').Replace(',', ' ').Replace('，', ' ')
            .Replace(';', ' ').Replace('；', ' ');
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !string.Equals(t, "sfx", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(t, "sound", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(t, "audio", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(t, "wav", StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .ToList();
        if (tokens.Count == 0)
        {
            return "Sound";
        }

        var display = string.Join(' ', tokens.Select(t => FolderNameNormalizer.ToDisplayName(t)));
        return display.Length > 100 ? display[..100].Trim() : display;
    }

    public static string BuildFileName(
        UcsCategory category,
        string description,
        int variation,
        string? subcategory = null)
    {
        var cat = UcsCatalog.ToPascalSegment(category.Name);
        var sub = string.IsNullOrWhiteSpace(subcategory)
            ? string.Empty
            : UcsCatalog.ToPascalSegment(subcategory.Trim());
        var desc = FolderNameNormalizer.SanitizeFileSegment(description);
        if (desc.Length == 0)
        {
            desc = "Sound";
        }

        var v = Math.Clamp(variation, 1, 99);
        var prefix = string.IsNullOrEmpty(sub)
            ? $"{category.CatId}_{cat}"
            : $"{category.CatId}_{cat}_{sub}";
        return $"{prefix}_{desc}_{v:00}";
    }

    /// <summary>
    /// 从文件夹名提取 UCS 子分类：去掉分类 ID、分类名和触发分类的第一个关键词。
    /// 例如 MAGIC CARTOON + MAG → Cartoon；Liquid + WAT → 空（不重复写 Liquid）；
    /// Magic Energy + MAG → Energy。
    /// </summary>
    public static string? BuildSubcategory(UcsCategory category, string? folderName)
    {
        var normalized = FolderNameNormalizer.NormalizeForComparison(folderName);
        if (normalized.Length == 0)
        {
            return null;
        }

        var remove = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            category.CatId,
        };
        foreach (var token in FolderNameNormalizer.Tokens(category.Name))
        {
            remove.Add(token);
        }

        foreach (var token in FolderNameNormalizer.Tokens(category.ChineseName))
        {
            remove.Add(token);
        }

        // 只去掉第一个命中的关键词，避免把 “Magic Buff” 这类有意义的子分类也删掉。
        foreach (var keyword in category.Keywords)
        {
            var key = FolderNameNormalizer.NormalizeForComparison(keyword);
            if (key.Length == 0)
            {
                continue;
            }

            var hit = key.Any(c => c >= 0x2E80 && c <= 0x9FFF)
                ? normalized.Contains(key, StringComparison.Ordinal)
                : FolderNameNormalizer.Tokens(normalized).Contains(key, StringComparer.OrdinalIgnoreCase);
            if (hit)
            {
                foreach (var token in FolderNameNormalizer.Tokens(key))
                {
                    remove.Add(token);
                }

                break;
            }
        }

        var remaining = FolderNameNormalizer.Tokens(normalized)
            .Where(t => !remove.Contains(t))
            .ToList();
        if (remaining.Count == 0)
        {
            return null;
        }

        // NormalizeForComparison 会把英文转成小写；子分类用于界面展示与文件名，
        // 这里按词首字母恢复可读的大小写，同时保留中文不变。
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
            FolderNameNormalizer.ToDisplayName(string.Join(' ', remaining)));
    }

    /// <summary>把原始文件名/文件夹名/已有分类推断成 UCS 风格目标名（不含扩展名）。</summary>
    public static string BuildFromOriginal(
        UcsCategory category,
        string? originalName,
        string? folderName,
        int fallbackVariation,
        out string description,
        out int variation)
    {
        description = BuildDescription(originalName, folderName, out var suffix);
        variation = suffix ?? Math.Max(1, fallbackVariation);
        return BuildFileName(category, description, variation);
    }

    /// <summary>UCS 官方四段式的默认署名（CreatorID）。用户可在界面改。</summary>
    public const string DefaultCreatorId = "WEN";

    /// <summary>
    /// 生成 UCS 8.2.1 官方四段式文件名（不含扩展名）：
    /// <c>CatID_FXName_CreatorID_SourceID</c>。
    ///
    /// 规范要点（universalcategorysystem.com）：
    /// - CatID 必须原样使用官方表里的写法，大写/大小写都不得改动；
    /// - 下划线 <c>_</c> 只能用于分隔四个字段，字段内部不得出现下划线；
    /// - FXName 是"看一眼就知道是什么"的短描述（建议 25 字符内），变体序号写在 FXName 末尾。
    /// </summary>
    public static string BuildUcsFileName(
        string catId,
        string fxName,
        string? creatorId,
        string? sourceId,
        int variation)
    {
        var cat = SanitizeBlock(catId, 24);
        if (cat.Length == 0)
        {
            cat = "MIS";
        }

        var desc = SanitizeBlock(fxName, 60);
        if (desc.Length == 0)
        {
            desc = "Sound";
        }

        var v = Math.Clamp(variation, 1, 99);
        var creator = SanitizeBlock(creatorId, 24);
        if (creator.Length == 0)
        {
            creator = DefaultCreatorId;
        }

        var source = SanitizeBlock(sourceId, 32);
        if (source.Length == 0)
        {
            source = "Library";
        }

        return $"{cat}_{desc} {v:00}_{creator}_{source}";
    }

    /// <summary>UCS 字段清洗：去掉非法字符与下划线（下划线是保留的分隔符），压缩空白。</summary>
    public static string SanitizeBlock(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        var lastWasSpace = true;
        foreach (var raw in text.Normalize(NormalizationForm.FormKC))
        {
            var ch = raw == '_' || Array.IndexOf(invalid, raw) >= 0 ? ' ' : raw;
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            builder.Append(ch);
            lastWasSpace = false;
        }

        var result = builder.ToString().Trim();
        if (result.Length > maxLength)
        {
            result = result[..maxLength].Trim();
        }

        return result;
    }
}
