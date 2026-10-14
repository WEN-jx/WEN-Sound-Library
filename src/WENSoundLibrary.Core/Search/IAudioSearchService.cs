namespace WENSoundLibrary.Core.Search;

using WENSoundLibrary.Core.Models;

/// <summary>
/// 统一检索条件（开发单 §3.4）。Text 走 FTS5；其余走索引过滤。
/// Cursor 非空 = keyset 续页（传回上一页 SearchPage.NextCursor）。
/// </summary>
public sealed record AudioSearchQuery(
    string? Text = null,
    IReadOnlyList<string>? LibraryIds = null,
    string? FolderPathPrefix = null,
    IReadOnlyList<string>? TagNames = null,
    string? CategoryId = null,
    bool? Favorite = null,
    IReadOnlyList<string>? Formats = null,
    double? MinDurationMs = null,
    double? MaxDurationMs = null,
    IReadOnlyList<int>? SampleRates = null,
    IReadOnlyList<int>? BitDepths = null,
    IReadOnlyList<AudioFileState>? States = null,
    AudioSortField SortField = AudioSortField.Name,
    bool Descending = false,
    int PageSize = 100,
    string? Cursor = null);

/// <summary>分页结果。NextCursor 为空 = 没有更多；ApproxTotal 为近似总数（大库可只给上下界）。</summary>
public sealed record SearchPage<T>(
    IReadOnlyList<T> Items,
    string? NextCursor,
    long ApproxTotal);

public interface IAudioSearchService
{
    Task<SearchPage<AudioListItem>> SearchAsync(AudioSearchQuery query, CancellationToken ct);
    Task<long> CountAsync(AudioSearchQuery query, CancellationToken ct);
    /// <summary>筛选器可选项（格式/采样率/位深/标签/分类的计数），供 UI 筛选区展示。</summary>
    Task<FacetSummary> GetFacetsAsync(AudioSearchQuery scope, CancellationToken ct);
}

public sealed record FacetSummary(
    IReadOnlyDictionary<string, long> Formats,
    IReadOnlyDictionary<int, long> SampleRates,
    IReadOnlyDictionary<int, long> BitDepths,
    IReadOnlyDictionary<string, long> Tags);
