namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 「垃圾索引」统计结果（V8.1）。
/// 把总量拆成资源分叉与非音频扩展名两类：后者才是旧版扫描的真误收录，
/// 前者是 macOS 拷盘副产品（数量可能上十万），混在一起报会让人以为要删音频。
/// </summary>
/// <param name="Total">命中的记录总数。</param>
/// <param name="ResourceForks">其中 <c>._</c> 前缀的 macOS 资源分叉数量。</param>
/// <param name="NonAudioByExtension">剩余部分按扩展名分布（已排除资源分叉）。</param>
public sealed record UnsupportedIndexStats(
    int Total,
    int ResourceForks,
    IReadOnlyList<(string Extension, int Count)> NonAudioByExtension)
{
    /// <summary>扩展名真正不受支持的数量（总数减去资源分叉）。</summary>
    public int NonAudioCount => Total - ResourceForks;

    public bool IsEmpty => Total == 0;

    /// <summary>给界面用的一句话摘要，例如「207,550 条：资源分叉 207,297 + 非音频 253」。</summary>
    public string ToSummary()
    {
        if (Total == 0)
        {
            return "干净——全部记录都是受支持的音频格式。";
        }

        var parts = new List<string>(2);
        if (ResourceForks > 0)
        {
            parts.Add($"macOS 资源分叉 {ResourceForks:N0} 条");
        }

        if (NonAudioCount > 0)
        {
            var detail = NonAudioByExtension.Count == 0
                ? string.Empty
                : "（" + string.Join("、", NonAudioByExtension.Take(6).Select(x => $"{x.Extension} {x.Count:N0}")) +
                  (NonAudioByExtension.Count > 6 ? " 等" : string.Empty) + "）";
            parts.Add($"非音频扩展名 {NonAudioCount:N0} 条{detail}");
        }

        return $"{Total:N0} 条：{string.Join(" + ", parts)}";
    }
}
