namespace WENSoundLibrary.Core.Search;

using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

/// <summary>
/// 统一检索服务（开发单 §3.4 / ARCHITECTURE §5）：FTS5 MATCH + 多维过滤 + keyset 游标分页 + facets。
/// 查询全部在后台线程执行（调用方负责 UI 不卡）；本类无静态可变状态，多实例可并发构造。
/// </summary>
public sealed class AudioSearchService : IAudioSearchService
{
    private readonly IDatabase _database;
    private readonly AudioFileRepository _files;
    private readonly IAppLog _log;

    public AudioSearchService(IDatabase database, IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _files = new AudioFileRepository(database);
        _log = log ?? NullAppLog.Instance;
    }

    public async Task<SearchPage<AudioListItem>> SearchAsync(AudioSearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        // 游标先解码：损坏直接抛 ArgumentException（不得让 UI 因伪造游标崩溃）。
        var cursor = query.Cursor is null ? null : SearchCursor.Decode(query.Cursor);
        var text = SearchTextParser.Parse(query.Text);

        try
        {
            return await SearchCoreAsync(query, text, cursor, ct);
        }
        catch (SqliteException ex) when (text.MatchExpression is not null)
        {
            // FTS MATCH 解析/执行失败（个别输入仍可能触发边界语法）：降级文件名 LIKE 并说明。
            _log.Warn($"FTS MATCH 失败，已降级为文件名 LIKE（表达式：{text.MatchExpression}）：{ex.Message}", ex);
            var fallback = new SearchTextFilter(null, SearchTextParser.ToLikePattern(query.Text!));
            return await SearchCoreAsync(query, fallback, cursor, ct);
        }
    }

    public async Task<long> CountAsync(AudioSearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var text = SearchTextParser.Parse(query.Text);
        try
        {
            return await _files.CountSearchAsync(query, text, ct);
        }
        catch (SqliteException ex) when (text.MatchExpression is not null)
        {
            _log.Warn($"FTS MATCH 失败（计数），已降级为文件名 LIKE（表达式：{text.MatchExpression}）：{ex.Message}", ex);
            return await _files.CountSearchAsync(query, new SearchTextFilter(null, SearchTextParser.ToLikePattern(query.Text!)), ct);
        }
    }

    public async Task<FacetSummary> GetFacetsAsync(AudioSearchQuery scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var text = SearchTextParser.Parse(scope.Text);
        try
        {
            return await _files.QueryFacetsAsync(scope, text, ct);
        }
        catch (SqliteException ex) when (text.MatchExpression is not null)
        {
            _log.Warn($"FTS MATCH 失败（facets），已降级为文件名 LIKE（表达式：{text.MatchExpression}）：{ex.Message}", ex);
            return await _files.QueryFacetsAsync(scope, new SearchTextFilter(null, SearchTextParser.ToLikePattern(scope.Text!)), ct);
        }
    }

    /// <summary>
    /// 检索内核：多取一行判定"还有更多"，据此生成 keyset 续页游标（禁 OFFSET 深翻页）。
    /// ApproxTotal 当前为精确 COUNT（施工单允许大库下 ~10% 误差或上下界，后续如成为
    /// 瓶颈可改为采样估算；计数与列表共用同一套过滤条件，语义一致）。
    /// </summary>
    private async Task<SearchPage<AudioListItem>> SearchCoreAsync(
        AudioSearchQuery query,
        SearchTextFilter text,
        SearchCursor? cursor,
        CancellationToken ct)
    {
        var pageSize = Math.Clamp(query.PageSize, 1, 1000);

        // 探测请求：LIMIT = pageSize + 1，多出的一行仅用于判断是否存在下一页。
        var probe = query with { PageSize = pageSize + 1 };

        // 先计数再取页：计数结果在"纯文本过滤"场景恰为 FTS 匹配数，透传给分页查询用于
        // 密集 FTS 前缀的计划选择（见 AudioFileRepository.QuerySearchItemsAsync），省一次重复计数。
        var total = await _files.CountSearchAsync(query, text, ct);
        var probed = await _files.QuerySearchItemsAsync(probe, text, cursor, ct, ftsMatchCount: total);

        var hasMore = probed.Count > pageSize;
        var items = probed.Count > pageSize ? probed.Take(pageSize).ToList() : probed;

        string? nextCursor = null;
        if (hasMore && items.Count > 0)
        {
            var last = items[^1];
            if (query.SortField == AudioSortField.Name)
            {
                nextCursor = SearchCursor.Encode(query.SortField, query.Descending, last.FileName, null, last.Id);
            }
            else
            {
                var sortValue = await ResolveSortValueAsync(last.Id, query.SortField, ct);
                nextCursor = SearchCursor.Encode(query.SortField, query.Descending, null, sortValue, last.Id);
            }
        }

        return new SearchPage<AudioListItem>(items, nextCursor, total);
    }

    /// <summary>
    /// 取末行数值排序键（Name 之外的排序字段游标值）。AudioListItem 只承载虚拟列表列，
    /// 时长/大小/时间排序的键值按 id 单行回查（排序键为 NULL 的行同样返回 null，
    /// 仓储侧按 NULL 队列语义继续翻页）。
    /// </summary>
    private async Task<long?> ResolveSortValueAsync(string audioFileId, AudioSortField field, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT duration_ms, file_size, modified_time_ms, first_seen_at_ms FROM audio_files WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", audioFileId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var ordinal = field switch
        {
            AudioSortField.DurationMs => 0,
            AudioSortField.FileSize => 1,
            AudioSortField.ModifiedTimeMs => 2,
            AudioSortField.CreatedAtMs => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "未知的排序字段。"),
        };

        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }
}
