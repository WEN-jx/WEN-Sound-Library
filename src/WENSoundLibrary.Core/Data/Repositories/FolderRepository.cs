using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>
/// 文件夹投影（folders 表）仓储：导航树/计数/缺失检测。
/// folders 行由 Scan 阶段整库重建（ReplaceFoldersAsync），计数通过 UpdateCountsAsync 增量维护。
/// </summary>
public sealed class FolderRepository
{
    private readonly IDatabase _database;

    public FolderRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>整库重建文件夹投影：单事务内先删后插（500 行/批）。</summary>
    public async Task<int> ReplaceFoldersAsync(string libraryId, IReadOnlyList<FolderRecord> folders, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return await _database.InTransactionAsync(async (conn, tx) =>
        {
            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM folders WHERE library_id = $l";
                del.Parameters.AddWithValue("$l", libraryId);
                await del.ExecuteNonQueryAsync(ct);
            }

            const int batchSize = 500;
            var inserted = 0;
            for (var offset = 0; offset < folders.Count; offset += batchSize)
            {
                var chunk = folders.Skip(offset).Take(batchSize).ToList();
                var rowTemplates = new List<string>(chunk.Count);
                for (var r = 0; r < chunk.Count; r++)
                {
                    var names = Enumerable.Range(0, 9).Select(i => $"$c{r}_{i}");
                    rowTemplates.Add("(" + string.Join(',', names) + ")");
                }

                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT INTO folders (id, library_id, path, parent_path, name, depth, file_count, missing_file_count, updated_at_ms) " +
                    "VALUES " + string.Join(',', rowTemplates) +
                    " ON CONFLICT(path) DO NOTHING";
                for (var r = 0; r < chunk.Count; r++)
                {
                    var f = chunk[r];
                    object?[] values =
                    [
                        f.Id, f.LibraryId, f.Path, f.ParentPath, f.Name, f.Depth,
                        f.FileCount, f.MissingFileCount, f.UpdatedAtMs,
                    ];
                    for (var i = 0; i < values.Length; i++)
                    {
                        cmd.Parameters.AddWithValue($"$c{r}_{i}", values[i] ?? DBNull.Value);
                    }
                }

                inserted += await cmd.ExecuteNonQueryAsync(ct);
            }

            return inserted;
        }, ct);
    }

    /// <summary>直接子级（depth 导航；parentPath 为 null 时返回根级）。</summary>
    public async Task<IReadOnlyList<FolderRecord>> GetChildrenAsync(string libraryId, string? parentPath, CancellationToken ct)
    {
        var result = new List<FolderRecord>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT id, library_id, path, parent_path, name, depth, file_count, missing_file_count, updated_at_ms " +
            "FROM folders WHERE library_id = $l " +
            (parentPath is null ? "AND depth = 0 " : "AND parent_path = $p ") +
            "ORDER BY name COLLATE NOCASE, path";
        cmd.Parameters.AddWithValue("$l", libraryId);
        if (parentPath is not null)
        {
            cmd.Parameters.AddWithValue("$p", parentPath);
        }

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapFolder(reader));
        }

        return result;
    }

    /// <summary>按路径 keyset 列举（全树重载/同步用，分批流式，禁 OFFSET）。</summary>
    public async IAsyncEnumerable<FolderRecord> StreamFoldersAsync(
        string libraryId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var lastPath = string.Empty;
        while (true)
        {
            var batch = new List<FolderRecord>();
            await using var cmd = _database.Connection.CreateCommand();
            cmd.CommandText =
                "SELECT id, library_id, path, parent_path, name, depth, file_count, missing_file_count, updated_at_ms " +
                "FROM folders WHERE library_id = $l AND path > $p ORDER BY path LIMIT $n";
            cmd.Parameters.AddWithValue("$l", libraryId);
            cmd.Parameters.AddWithValue("$p", lastPath);
            cmd.Parameters.AddWithValue("$n", 500);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                batch.Add(MapFolder(reader));
            }

            if (batch.Count == 0)
            {
                yield break;
            }

            foreach (var folder in batch)
            {
                yield return folder;
            }

            if (batch.Count < 500)
            {
                yield break;
            }

            lastPath = batch[^1].Path;
        }
    }

    public async Task<bool> UpdateCountsAsync(string path, int fileCount, int missingFileCount, long updatedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE folders SET file_count = $fc, missing_file_count = $mfc, updated_at_ms = $uat WHERE path = $p";
        cmd.Parameters.AddWithValue("$fc", fileCount);
        cmd.Parameters.AddWithValue("$mfc", missingFileCount);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$p", path);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private static FolderRecord MapFolder(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        LibraryId: reader.GetString(1),
        Path: reader.GetString(2),
        ParentPath: reader.GetString(3),
        Name: reader.GetString(4),
        Depth: reader.GetInt32(5),
        FileCount: reader.GetInt32(6),
        MissingFileCount: reader.GetInt32(7),
        UpdatedAtMs: reader.GetInt64(8));
}
