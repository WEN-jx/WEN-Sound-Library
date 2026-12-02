namespace WENSoundLibrary.Core.Search;

using System.Collections.Concurrent;

/// <summary>
/// 检索词的同义词扩展：把用户输入的中文声音术语，扩展成 UCS 官方词典里的英文术语。
///
/// 为什么需要：素材库里大量文件是英文命名（<c>AMBTown_LiverpoolEarly Rainy Morning.wav</c>），
/// 而我们的界面、分类、命名模板全是中文。没有扩展时搜「雨」只能命中文件名里真的写了「雨」的极少数，
/// 用户会以为库里没这条素材。
///
/// 数据来源：Core 自带的 <c>ucs_8.2.1.json</c>（UCS 官方表，CC0，含 752 条子类的中英文名与同义词）。
/// 这是**离线词典匹配**，不是 AI 翻译：只对词典里出现过的声音术语生效，命中不了就原样检索。
/// 好处是零网络、零成本、结果可预期；代价是覆盖面受词典限制（这正是后续接本地翻译模型的位置）。
/// </summary>
public static class SearchTermExpander
{
    /// <summary>单个术语最多扩展的同义词数量。太多会把「雨」扩成整页水声，反而稀释结果。</summary>
    private const int MaxSynonyms = 6;

    /// <summary>英文同义词最短长度：太短的（gas / pop / air）区分度低，留着只会灌水。</summary>
    private const int MinAsciiLength = 3;

    /// <summary>扩展结果缓存（术语 → 英文同义词）。词典是只读的，进程内缓存足够。</summary>
    private static readonly ConcurrentDictionary<string, string[]> Cache = new(StringComparer.Ordinal);

    /// <summary>总开关（设置里可关；关掉后检索行为与旧版完全一致）。</summary>
    public static bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 把单个中文术语扩展成英文同义词；无需扩展（非中文 / 词典无命中 / 已关闭）时返回空。
    /// </summary>
    public static IReadOnlyList<string> SynonymsOf(string term)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(term))
        {
            return [];
        }

        var key = term.Trim();
        if (!ContainsChinese(key))
        {
            return [];
        }

        return Cache.GetOrAdd(key, Build);
    }

    /// <summary>
    /// 构造 FTS5 的 OR 组：<c>("雨" OR rain OR drizzle)</c>；无扩展时返回 null（调用方用原词）。
    /// 中文原词加引号当短语处理，避免被当成 FTS 语法片段。
    /// </summary>
    public static string? BuildOrExpression(string term)
    {
        var synonyms = SynonymsOf(term);
        if (synonyms.Count == 0)
        {
            return null;
        }

        var parts = new List<string>(synonyms.Count + 1) { Quote(term.Trim(), force: true) };
        parts.AddRange(synonyms.Select(x => Quote(x, force: false)));
        return "(" + string.Join(" OR ", parts) + ")";
    }

    /// <summary>
    /// 解释一次查询里发生了哪些扩展，供界面提示（"已自动匹配英文术语：rain、drizzle"）。
    /// 结果只用于展示，不参与检索。
    /// </summary>
    public static IReadOnlyList<(string Term, IReadOnlyList<string> Synonyms)> Explain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var result = new List<(string, IReadOnlyList<string>)>();
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // 引号短语是精确检索，不扩展，也就不提示。
            if (token.StartsWith('"'))
            {
                continue;
            }

            var bare = token.TrimEnd('*');
            var synonyms = SynonymsOf(bare);
            if (synonyms.Count > 0)
            {
                result.Add((bare, synonyms));
            }
        }

        return result;
    }

    /// <summary>含 CJK 统一汉字即视为中文术语。</summary>
    public static bool ContainsChinese(string text)    {
        foreach (var ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                return true;
            }
        }

        return false;
    }

    private static string[] Build(string term)
    {
        if (!Ai.UcsOfficialCatalog.IsAvailable)
        {
            return [];
        }

        // 候选打分：完全等于中文子类名的排最前（"雨" → RAIN 系列），
        // 其次是关键词里恰好有这个词的（"雨" 在 RAINK 里），最后才是包含关系。
        // 英文候选按「在多少个匹配条目里出现」加权——UCS 的关键词是字母序，
        // 直接取前 N 个会把 drizzle 排在 rain 前面（d 在 r 前），反而漏掉最该给的词。
        var wordScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Ai.UcsOfficialCatalog.All)
        {
            var score = 0;
            if (string.Equals(entry.SubZh, term, StringComparison.Ordinal))
            {
                score = 30;
            }
            else if (entry.Keywords.Any(k => string.Equals(k, term, StringComparison.Ordinal)))
            {
                score = 20;
            }
            else if (entry.Keywords.Any(k => k.Contains(term, StringComparison.Ordinal)))
            {
                score = 8;
            }
            else if (entry.CategoryZh.Contains(term, StringComparison.Ordinal))
            {
                score = 4;
            }

            if (score == 0)
            {
                continue;
            }

            // 通用子类（GENERAL / MISC）的词最能代表这个概念本身，优先取。
            if (string.Equals(entry.SubEn, "GENERAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.SubEn, "MISC", StringComparison.OrdinalIgnoreCase))
            {
                score += 6;
            }

            var words = CollectWords(entry, term);
            if (words.Length == 0)
            {
                continue;
            }

            foreach (var word in words)
            {
                wordScores.TryGetValue(word, out var accumulated);
                // CatID 就是这个概念的官方英文名（RAIN / DOOR / WIND）：命中时强度最高，
                // 保证"雨 → rain"不会被字母序更靠前的同义词挤出去。
                var bonus = string.Equals(word, entry.CatId, StringComparison.OrdinalIgnoreCase) ? 200 : 0;
                wordScores[word] = accumulated + score + bonus;
            }
        }

        if (wordScores.Count == 0)
        {
            return [];
        }

        // 出现条目数本身也是信号：跨多个子类都有的词（rain / door）比只在一个子类里出现的更通用。
        return wordScores
            .OrderByDescending(kv => kv.Value)
            .Select(kv => kv.Key)
            .Take(MaxSynonyms)
            .ToArray();
    }

    /// <summary>取一条 UCS 条目的英文词：子类名 + 英文关键词（按原顺序，越靠前越常用）。</summary>
    private static string[] CollectWords(Ai.UcsOfficialEntry entry, string zhTerm)
    {
        var words = new List<string>(12) { entry.SubEn };
        words.AddRange(entry.Keywords);

        var results = new List<string>(words.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in words)
        {
            // UCS 关键词里大小写混排（RAIN / Hail / drizzle），统一小写：
            // 既让提示文案一致，也避免 FTS 查询里出现看似不同的同一个词。
            var word = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (word.Length < MinAsciiLength || !IsAsciiWord(word))
            {
                continue;
            }

            // 子类名形如 GENERAL / MISC 本身没有检索意义。
            if (string.Equals(word, "GENERAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "MISC", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // 关键词里可能混着中文（例如"雨声器"），一律跳过。
            if (ContainsChinese(word) || !seen.Add(word))
            {
                continue;
            }

            results.Add(word);
        }

        _ = zhTerm;
        return results.ToArray();
    }

    /// <summary>仅由 ASCII 字母、数字、空格、连字符构成的词（UCS 关键词里也混有短语）。</summary>
    private static bool IsAsciiWord(string word)
    {
        var hasLetter = false;
        foreach (var ch in word)
        {
            if (ch < 0x80 && char.IsLetter(ch))
            {
                hasLetter = true;
                continue;
            }

            if (ch >= 0x80)
            {
                return false;
            }

            if (!char.IsDigit(ch) && ch != ' ' && ch != '-')
            {
                return false;
            }
        }

        return hasLetter;
    }

    /// <summary>FTS5 短语转义：双引号翻倍。force=true 时中文原词也加引号。</summary>
    private static string Quote(string value, bool force)
    {
        var needsQuote = force
            || value.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_');
        return needsQuote ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
