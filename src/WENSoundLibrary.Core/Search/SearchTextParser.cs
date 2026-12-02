namespace WENSoundLibrary.Core.Search;

/// <summary>
/// 检索文本解析（施工单 §A）：
/// 引号短语 → FTS5 短语；词尾 <c>*</c> → 前缀查询；多词 → 隐式 AND；
/// 词中去除会破坏 MATCH 语法的字符（引号/括号/冒号/连字符/点等）；仅剩标点无法构成
/// 合法 MATCH 时降级为文件名 LIKE（<see cref="SearchTextFilter.LikePattern"/>，
/// 通配符已按 ESCAPE '\' 转义），由服务层记录日志说明。
/// </summary>
public static class SearchTextParser
{
    /// <summary>解析用户输入；null/空白 = 无文本过滤。</summary>
    public static SearchTextFilter Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new SearchTextFilter(null, null);
        }

        var fragments = new List<string>();
        foreach (var (isPhrase, value) in Tokenize(text))
        {
            if (isPhrase)
            {
                var phrase = BuildPhrase(value);
                if (phrase is not null)
                {
                    fragments.Add(phrase);
                }
            }
            else
            {
                // 裸词按分隔符拆成多个 AND 词（连字符/点/冒号等仅是视觉分隔，
                // 不是词的一部分）："sfx-000123" → "sfx AND 000123"。
                fragments.AddRange(BuildWords(value));
            }
        }

        if (fragments.Count == 0)
        {
            // 输入整体无法构成合法 MATCH（例如纯标点 "()"）：降级为文件名 LIKE，
            // 用户期望按字面找到文件名包含这些字符的文件。
            return new SearchTextFilter(null, BuildLikePattern(text));
        }

        // FTS5 多个裸词/短语之间以空格分隔 = 隐式 AND（DATA_MODEL §4）。
        return new SearchTextFilter(string.Join(' ', fragments), null);
    }

    /// <summary>切分为 (是否短语, 文本)；引号包裹的片段为一个短语 token。</summary>
    private static List<(bool IsPhrase, string Value)> Tokenize(string text)
    {
        var tokens = new List<(bool, string)>();
        var index = 0;
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (text[index] == '"')
            {
                var end = text.IndexOf('"', index + 1);
                var inner = end < 0 ? text[(index + 1)..] : text[(index + 1)..end];
                tokens.Add((true, inner));
                index = end < 0 ? text.Length : end + 1;
                continue;
            }

            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]) && text[index] != '"')
            {
                index++;
            }

            tokens.Add((false, text[start..index]));
        }

        return tokens;
    }

    /// <summary>短语 token：内部引号按 FTS5 规则翻倍转义；空白内容丢弃。</summary>
    private static string? BuildPhrase(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : "\"" + trimmed.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// 裸词 token 拆词：词尾 <c>*</c> = 最后一个词的前缀查询；正文按 Unicode 字母/数字/下划线
    /// 切分为连续段（剔除引号、括号、冒号、连字符、点等 MATCH 元字符，从源头避免语法错误）；
    /// 清洗后为空的段丢弃（例如 "-"）。全部丢弃时返回空列表。
    /// </summary>
    private static List<string> BuildWords(string word)
    {
        var prefix = false;
        var body = word;
        if (body.EndsWith('*'))
        {
            prefix = true;
            body = body[..^1];
        }

        var terms = new List<string>();
        var current = new System.Text.StringBuilder(body.Length);
        foreach (var ch in body)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                terms.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            terms.Add(current.ToString());
        }

        if (terms.Count == 0)
        {
            return terms;
        }

        if (prefix)
        {
            terms[^1] += "*";
        }

        // 中文术语 → UCS 词典里的英文同义词（"雨" 也能搜到 Rainy Morning.wav）。
        // 词典没命中就原样返回，检索行为与旧版一致。
        return terms.Select(ExpandTerm).ToList();
    }

    /// <summary>
    /// 对单个检索词做同义词扩展。中文词生成 <c>("雨" OR rain OR drizzle)</c>；
    /// 英文词、词典无命中的词原样返回（前缀 <c>*</c> 保留）。
    /// 中文不做前缀查询：汉字没有词形变化，<c>*</c> 只会拖慢查询。
    /// </summary>
    private static string ExpandTerm(string term)
    {
        var hasPrefix = term.EndsWith('*');
        var bare = hasPrefix ? term[..^1] : term;
        if (!SearchTermExpander.ContainsChinese(bare))
        {
            return term;
        }

        return SearchTermExpander.BuildOrExpression(bare) ?? bare;
    }

    /// <summary>
    /// 由原始文本构造 LIKE 降级模式（FTS MATCH 执行失败时服务层重试用；
    /// 通配符已按 ESCAPE '\' 转义）。
    /// </summary>
    public static string ToLikePattern(string text) => BuildLikePattern(text);

    /// <summary>LIKE 降级模式：%text%，并按 ESCAPE '\' 转义 \、%、_ 三类通配符。</summary>
    private static string BuildLikePattern(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length + 2);
        builder.Append('%');
        foreach (var ch in text)
        {
            if (ch is '\\' or '%' or '_')
            {
                builder.Append('\\');
            }

            builder.Append(ch);
        }

        builder.Append('%');
        return builder.ToString();
    }
}
