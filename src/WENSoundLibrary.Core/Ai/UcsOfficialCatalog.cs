namespace WENSoundLibrary.Core.Ai;

using System.Text;
using System.Text.Json;

/// <summary>
/// 一条 UCS 8.2.1 官方分类：CatID = 大类缩写 + 子类缩写（例如 WATER + FLOW → WATRFlow）。
/// 名称与同义词来自官方公开表（CC0），中文名取自官方简体中文版。
/// </summary>
public sealed record UcsOfficialEntry(
    string CatId,
    string CategoryEn,
    string CategoryZh,
    string SubEn,
    string SubZh,
    IReadOnlyList<string> Keywords)
{
    /// <summary>文件名首段（UCS 规定 CatID 必须原样使用，大小写不得改动）。</summary>
    public string FilePrefix => CatId;

    /// <summary>界面展示：<c>WATRFlow · 水流</c>。</summary>
    public string Label => $"{CatId} · {SubZh}";

    /// <summary>两级展示的第二级：<c>水 · 水流</c>。</summary>
    public string PathLabel => $"{CategoryZh} · {SubZh}";
}

/// <summary>
/// UCS 8.2.1 官方分类目录（82 大类 / 752 子类）与 AudioSet 标签 → CatID 的两段式匹配。
///
/// 为什么不用「全库同义词搜索」：UCS 同义词是为反向检索设计的，含大量跨类通用词
/// （water / fire / metal 同时出现在多个大类里），直接用会把"水声"判成"魔法元素"。
/// 这里改为两段式：
/// 1) 先用大类关键词表（<c>categories</c>）把标签锁定到 82 个大类之一；
/// 2) 再只在该大类内部，用中文子类名/中文同义词/英文短语挑子类；
/// 3) 仍然分不出时收敛到该大类的 GENERAL / MISC，而不是乱猜一个具体子类。
/// </summary>
public static class UcsOfficialCatalog
{
    private const string ResourceRelativePath = "Ai/Models/ucs_8.2.1.json";

    /// <summary>单字中文关键词只允许整串相等匹配（例如 zh="门"），否则 "布" 会命中 "瀑布"。</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Lazy<Snapshot> State = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Snapshot Data => State.Value;

    /// <summary>官方子类总数（数据缺失时为 0，界面据此提示）。</summary>
    public static int Count => Data.Entries.Count;

    public static string Version => Data.Version;

    /// <summary>加载失败原因；为空表示可用。绝不抛异常（AI 不可用不能拖垮启动）。</summary>
    public static string? LoadError => Data.Error;

    public static bool IsAvailable => Data.Entries.Count > 0;

    public static IReadOnlyList<UcsOfficialEntry> All => Data.Entries;

    public static UcsOfficialEntry? ByCatId(string? catId)
        => !string.IsNullOrWhiteSpace(catId) && Data.ByCatId.TryGetValue(catId.Trim(), out var e)
            ? e
            : null;

    public static IReadOnlyList<UcsOfficialEntry> ByCategory(string? categoryEn)
        => !string.IsNullOrWhiteSpace(categoryEn) && Data.ByCategory.TryGetValue(categoryEn.Trim(), out var list)
            ? list
            : [];

    /// <summary>
    /// 标签 → 最贴近的 UCS 大类（返回大类英文名，例如 WIND / WATER / DOORS）。
    /// 命中不足时返回 null，交给调用方按项目既有分类兜底。
    /// </summary>
    public static string? MatchCategory(string? labelEn, string? labelZh)
    {
        if (!IsAvailable)
        {
            return null;
        }

        var (labelPadded, labelTokens) = Tokenize(labelEn);
        var zh = Normalize(labelZh);
        string? best = null;
        var bestScore = 0d;

        foreach (var (category, keywords) in Data.CategoryKeywords)
        {
            var score = ScoreCategory(keywords, labelPadded, labelTokens, zh);
            if (score > bestScore)
            {
                bestScore = score;
                best = category;
            }
        }

        return bestScore > 0 ? best : null;
    }

    /// <summary>大类内部挑子类：只在候选内部比较，避免跨类误判。</summary>
    public static UcsOfficialEntry? MatchSubcategory(string? categoryEn, string? labelEn, string? labelZh)
    {
        var candidates = ByCategory(categoryEn);
        if (candidates.Count == 0)
        {
            return null;
        }

        var (labelPadded, labelTokens) = Tokenize(labelEn);
        var zh = Normalize(labelZh);

        // 大类级关键词（"门"/"water"/"枪声"…）只能证明"它属于这个大类"，不能证明"它是哪个子类"。
        // 否则 "Door" 会因为某子类同义词里恰好写了"门"而落到"特殊材料门"，比"其它"更误导。
        var categoryKeywords = NormalizeKeywords(
            Data.CategoryKeywords.TryGetValue(categoryEn!.Trim(), out var kws) ? kws : []);

        double bestScore = -1;
        UcsOfficialEntry? best = null;
        double defaultScore = -1;
        UcsOfficialEntry? defaultEntry = null;

        foreach (var entry in candidates)
        {
            var score = ScoreSubcategory(entry, labelPadded, labelTokens, zh, categoryKeywords);
            if (score > bestScore)
            {
                bestScore = score;
                best = entry;
            }

            // GENERAL / MISC 是大类内的“兜底子类”，泛化标签优先落到这里。
            if (IsGenericSubcategory(entry.SubEn) && score > defaultScore)
            {
                defaultScore = score;
                defaultEntry = entry;
            }
        }

        // 只有当具体子类的证据明显强于兜底子类时才采用（阈值 250 相当于“子类中文名精确命中”）。
        return defaultEntry is not null && bestScore < defaultScore + 250
            ? defaultEntry
            : best ?? defaultEntry;
    }

    private static HashSet<string> NormalizeKeywords(IReadOnlyList<string> keywords)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var keyword in keywords)
        {
            var normalized = Normalize(keyword);
            if (normalized.Length > 0)
            {
                set.Add(normalized);
            }
        }

        return set;
    }

    private static bool IsGenericSubcategory(string? subEn)
        => string.Equals(subEn, "GENERAL", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(subEn, "MISC", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(subEn, "OTHER", StringComparison.OrdinalIgnoreCase);

    private static double ScoreCategory(
        IReadOnlyList<string> keywords,
        string labelPadded,
        IReadOnlySet<string> labelTokens,
        string zh)
    {
        var score = 0d;
        foreach (var keyword in keywords)
        {
            var k = Normalize(keyword);
            if (k.Length == 0)
            {
                continue;
            }

            if (IsCjk(k))
            {
                if (string.Equals(zh, k, StringComparison.Ordinal))
                {
                    score = Math.Max(score, 30);
                }
                else if (k.Length >= 2 && zh.Contains(k, StringComparison.Ordinal))
                {
                    score = Math.Max(score, 16 + (2 * k.Length));
                }

                continue;
            }

            if (k.Contains(' ', StringComparison.Ordinal))
            {
                if (labelPadded.Contains($" {k} ", StringComparison.Ordinal))
                {
                    score = Math.Max(score, 30 + (3 * k.Length));
                }
            }
            else if (labelTokens.Contains(k))
            {
                score = Math.Max(score, 12 + (2 * k.Length));
            }
        }

        return score;
    }

    private static double ScoreSubcategory(
        UcsOfficialEntry entry,
        string labelPadded,
        IReadOnlySet<string> labelTokens,
        string zh,
        HashSet<string> categoryKeywords)
    {
        var score = 0d;
        var subZh = Normalize(entry.SubZh);
        if (zh.Length > 0 && subZh.Length > 0)
        {
            if (string.Equals(zh, subZh, StringComparison.Ordinal))
            {
                score = Math.Max(score, 400);
            }
            else if (subZh.Length >= 2 && zh.Contains(subZh, StringComparison.Ordinal))
            {
                score = Math.Max(score, 220 + subZh.Length);
            }
            else if (zh.Length >= 2 && subZh.Length >= 1 && zh.Contains(subZh, StringComparison.Ordinal))
            {
                // 子类中文名是标签的一部分（"雷声" ⊃ "雷"、"水滴" ⊃ "滴"）。
                // 只和子类名比较，不和任意同义词比较，避免"布"命中"瀑布"这类噪声。
                score = Math.Max(score, 260);
            }
        }

        foreach (var keyword in entry.Keywords)
        {
            var k = Normalize(keyword);
            if (k.Length == 0 || categoryKeywords.Contains(k))
            {
                continue;
            }

            if (IsCjk(k))
            {
                if (string.Equals(zh, k, StringComparison.Ordinal))
                {
                    score = Math.Max(score, 430);
                }
                else if (k.Length >= 2 && zh.Contains(k, StringComparison.Ordinal))
                {
                    score = Math.Max(score, 200 + (2 * k.Length));
                }

                continue;
            }

            if (k.Contains(' ', StringComparison.Ordinal))
            {
                if (labelPadded.Contains($" {k} ", StringComparison.Ordinal))
                {
                    score = Math.Max(score, 140 + (3 * k.Length));
                }
            }
            else if (labelTokens.Contains(k))
            {
                score = Math.Max(score, 50 + (2 * k.Length));
            }
        }

        return score;
    }

    /// <summary>归一化：NFKC → 小写 → 非字母数字/汉字折叠为空格 → 压缩空白。</summary>
    internal static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        var lastWasSpace = true;
        foreach (var ch in normalized)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim();
    }

    private static (string Padded, IReadOnlySet<string> Tokens) Tokenize(string? labelEn)
    {
        var normalized = Normalize(labelEn);
        if (normalized.Length == 0)
        {
            return (string.Empty, new HashSet<string>(StringComparer.Ordinal));
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 1 && !StopWords.Contains(t))
            .ToHashSet(StringComparer.Ordinal);
        return ($" {normalized} ", tokens);
    }

    private static bool IsCjk(string text)
        => text.Any(c => c >= 0x4E00 && c <= 0x9FFF);

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "of", "and", "or", "in", "on", "with", "noise", "sound", "sounds", "etc",
    };

    // ------------------------------------------------------------------
    // 数据加载
    // ------------------------------------------------------------------

    private sealed record Snapshot(
        string Version,
        IReadOnlyList<UcsOfficialEntry> Entries,
        IReadOnlyDictionary<string, UcsOfficialEntry> ByCatId,
        IReadOnlyDictionary<string, IReadOnlyList<UcsOfficialEntry>> ByCategory,
        IReadOnlyDictionary<string, IReadOnlyList<string>> CategoryKeywords,
        string? Error);

    private static Snapshot Load()
    {
        try
        {
            var path = LocateDataFile();
            if (path is null)
            {
                return Empty($"找不到 UCS 分类表：{ResourceRelativePath}");
            }

            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;

            var version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "8.2.1" : "8.2.1";

            var entries = new List<UcsOfficialEntry>(800);
            if (root.TryGetProperty("entries", out var entriesElement))
            {
                foreach (var item in entriesElement.EnumerateArray())
                {
                    var catId = ReadString(item, "i");
                    if (string.IsNullOrWhiteSpace(catId))
                    {
                        continue;
                    }

                    var keywords = new List<string>(8);
                    if (item.TryGetProperty("k", out var kElement) && kElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var keyword in kElement.EnumerateArray())
                        {
                            var text = keyword.GetString();
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                keywords.Add(text);
                            }
                        }
                    }

                    entries.Add(new UcsOfficialEntry(
                        catId.Trim(),
                        ReadString(item, "c") ?? string.Empty,
                        ReadString(item, "z") ?? string.Empty,
                        ReadString(item, "s") ?? string.Empty,
                        ReadString(item, "sz") ?? string.Empty,
                        keywords));
                }
            }

            var categoryKeywords = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("categories", out var catElement) && catElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in catElement.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var list = property.Value.EnumerateArray()
                        .Select(x => x.GetString())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Select(x => x!.Trim())
                        .ToList();
                    if (list.Count > 0)
                    {
                        categoryKeywords[property.Name] = list;
                    }
                }
            }

            if (entries.Count == 0)
            {
                return Empty("UCS 分类表为空");
            }

            var byCatId = new Dictionary<string, UcsOfficialEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                byCatId[entry.CatId] = entry;
            }

            var byCategory = entries
                .GroupBy(e => e.CategoryEn, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<UcsOfficialEntry>)g.ToList(), StringComparer.OrdinalIgnoreCase);

            return new Snapshot(version, entries, byCatId, byCategory, categoryKeywords, null);
        }
        catch (Exception ex)
        {
            return Empty($"UCS 分类表加载失败：{ex.Message}");
        }
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static Snapshot Empty(string error)
        => new(
            "unknown",
            [],
            new Dictionary<string, UcsOfficialEntry>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<UcsOfficialEntry>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            error);

    /// <summary>发布/开发两态都能找到数据文件：输出目录 → 当前目录 → 逐级向上。</summary>
    private static string? LocateDataFile()
    {
        var relative = ResourceRelativePath.Replace('/', Path.DirectorySeparatorChar);
        var probes = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, relative),
            Path.Combine(Directory.GetCurrentDirectory(), relative),
        };

        // 从 App 输出目录向上最多三级（开发态 bin/Release/net10.0-windows/win-x64）。
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 4 && dir is not null; i++)
        {
            probes.Add(Path.Combine(dir.FullName, relative));
            dir = dir.Parent;
        }

        return probes.FirstOrDefault(File.Exists);
    }
}
