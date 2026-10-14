namespace WENSoundLibrary.Core.Search;

using WENSoundLibrary.Core.Models;

/// <summary>
/// 文本过滤条件（服务层解析用户输入后的产物）：
/// <see cref="MatchExpression"/> 非空 = files_fts MATCH；<see cref="LikePattern"/> 非空 = 文件名 LIKE 降级
/// （FTS 解析失败时；通配符已转义，仓储侧加 ESCAPE '\'）。两者至多一个非空。
/// </summary>
public sealed record SearchTextFilter(string? MatchExpression, string? LikePattern);

/// <summary>
/// keyset 游标（检索层解码产物；DATA_MODEL §4：排序键 + id 双重游标）。
/// Name 排序要求 <see cref="AfterFileName"/>；其余排序键为可空值 <see cref="AfterSortValue"/>
/// （null = 上一页末行排序键为 NULL，仓储按 NULL 队列语义翻页）。
/// </summary>
public sealed record SearchCursor(
    AudioSortField SortField,
    bool Descending,
    string? AfterFileName,
    long? AfterSortValue,
    string AfterId)
{
    private const string CursorPrefix = "v1";
    private const char Separator = '|';

    /// <summary>
    /// 编码游标为 Base64Url 紧凑文本（排序字段 + 方向 + 排序键 + id）。
    /// 仅封装，不校验调用方传入键值的一致性（构造侧保证）。
    /// </summary>
    public static string Encode(
        AudioSortField sortField,
        bool descending,
        string? afterFileName,
        long? afterSortValue,
        string afterId)
    {
        var raw = string.Join(
            Separator,
            CursorPrefix,
            ((int)sortField).ToString(System.Globalization.CultureInfo.InvariantCulture),
            descending ? "1" : "0",
            afterFileName ?? string.Empty,
            afterSortValue?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            afterId);
        var bytes = System.Text.Encoding.UTF8.GetBytes(raw);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// 解码游标。任何损坏（Base64 非法、段数不符、未知排序字段、Name 缺文件名键、
    /// 数值键非法、id 为空）一律抛 <see cref="ArgumentException"/>——调用方不得因伪造游标崩溃
    /// （施工单 §A：解析失败抛 ArgumentException）。
    /// </summary>
    public static SearchCursor Decode(string encoded)
    {
        ArgumentException.ThrowIfNullOrEmpty(encoded);

        string raw;
        try
        {
            var base64 = encoded.Replace('-', '+').Replace('_', '/');
            var padding = base64.Length % 4;
            if (padding != 0)
            {
                base64 += new string('=', 4 - padding);
            }

            raw = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("游标不是合法的 Base64 文本。", nameof(encoded), ex);
        }

        var parts = raw.Split(Separator);
        if (parts.Length != 6 || parts[0] != CursorPrefix)
        {
            throw new ArgumentException("游标格式无法识别。", nameof(encoded));
        }

        if (!int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var fieldValue)
            || !Enum.IsDefined(typeof(AudioSortField), fieldValue))
        {
            throw new ArgumentException("游标包含未知的排序字段。", nameof(encoded));
        }

        if (parts[2] is not ("0" or "1"))
        {
            throw new ArgumentException("游标排序方向无法识别。", nameof(encoded));
        }

        var sortField = (AudioSortField)fieldValue;
        var descending = parts[2] == "1";
        var afterFileName = parts[3];
        var sortValueText = parts[4];
        var afterId = parts[5];

        if (string.IsNullOrEmpty(afterId))
        {
            throw new ArgumentException("游标缺少 id 决胜键。", nameof(encoded));
        }

        if (sortField == AudioSortField.Name && afterFileName.Length == 0)
        {
            throw new ArgumentException("Name 排序的游标必须携带文件名排序键。", nameof(encoded));
        }

        long? afterSortValue = null;
        if (sortValueText.Length > 0)
        {
            if (!long.TryParse(sortValueText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                throw new ArgumentException("游标数值排序键无法解析。", nameof(encoded));
            }

            afterSortValue = parsed;
        }

        return new SearchCursor(sortField, descending, afterFileName.Length == 0 ? null : afterFileName, afterSortValue, afterId);
    }
}
