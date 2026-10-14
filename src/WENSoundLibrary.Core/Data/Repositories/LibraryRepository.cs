using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Data;

/// <summary>音效库（libraries 表）仓储。</summary>
public sealed class LibraryRepository
{
    private readonly IDatabase _database;

    public LibraryRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    public async Task InsertAsync(SoundLibrary library, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(library);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO libraries (id, name, root_path, volume_id, is_removed, created_at_ms, updated_at_ms, last_scan_at_ms) " +
            "VALUES ($id, $name, $root, $vol, $rem, $cat, $uat, $lsa)";
        BindLibrary(cmd, library);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> UpdateAsync(SoundLibrary library, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(library);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE libraries SET name = $name, root_path = $root, volume_id = $vol, is_removed = $rem, " +
            "updated_at_ms = $uat, last_scan_at_ms = $lsa WHERE id = $id";
        BindLibrary(cmd, library);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<SoundLibrary?> GetByIdAsync(string id, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {LibraryColumns} FROM libraries WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapLibrary(reader) : null;
    }

    public async Task<SoundLibrary?> GetByRootPathAsync(string rootPath, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {LibraryColumns} FROM libraries WHERE root_path = $root";
        cmd.Parameters.AddWithValue("$root", rootPath);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapLibrary(reader) : null;
    }

    /// <summary>列出未移除的音效库（导航树用；libraries 表规模有界，非音频文件量级）。</summary>
    public async Task<IReadOnlyList<SoundLibrary>> ListActiveAsync(CancellationToken ct)
        => await ListAsync("is_removed = 0", ct);

    public async Task<IReadOnlyList<SoundLibrary>> ListAllAsync(CancellationToken ct)
        => await ListAsync(null, ct);

    public async Task<bool> MarkRemovedAsync(string id, long updatedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "UPDATE libraries SET is_removed = 1, updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>扫描完成回调：更新 last_scan_at_ms。</summary>
    public async Task<bool> TouchScannedAsync(string id, long lastScanAtMs, long updatedAtMs, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "UPDATE libraries SET last_scan_at_ms = $lsa, updated_at_ms = $uat WHERE id = $id";
        cmd.Parameters.AddWithValue("$lsa", lastScanAtMs);
        cmd.Parameters.AddWithValue("$uat", updatedAtMs);
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private async Task<IReadOnlyList<SoundLibrary>> ListAsync(string? where, CancellationToken ct)
    {
        var result = new List<SoundLibrary>();
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = $"SELECT {LibraryColumns} FROM libraries " +
                          (where is null ? string.Empty : $"WHERE {where} ") +
                          "ORDER BY name COLLATE NOCASE, id";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(MapLibrary(reader));
        }

        return result;
    }

    private const string LibraryColumns =
        "id, name, root_path, volume_id, is_removed, created_at_ms, updated_at_ms, last_scan_at_ms";

    private static void BindLibrary(SqliteCommand cmd, SoundLibrary library)
    {
        cmd.Parameters.AddWithValue("$id", library.Id);
        cmd.Parameters.AddWithValue("$name", library.Name);
        cmd.Parameters.AddWithValue("$root", library.RootPath);
        cmd.Parameters.AddWithValue("$vol", (object?)library.VolumeId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rem", library.IsRemoved ? 1 : 0);
        cmd.Parameters.AddWithValue("$cat", library.CreatedAtMs);
        cmd.Parameters.AddWithValue("$uat", library.UpdatedAtMs);
        cmd.Parameters.AddWithValue("$lsa", (object?)library.LastScanAtMs ?? DBNull.Value);
    }

    private static SoundLibrary MapLibrary(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        Name: reader.GetString(1),
        RootPath: reader.GetString(2),
        VolumeId: reader.IsDBNull(3) ? null : reader.GetString(3),
        IsRemoved: reader.GetInt64(4) != 0,
        CreatedAtMs: reader.GetInt64(5),
        UpdatedAtMs: reader.GetInt64(6),
        LastScanAtMs: reader.IsDBNull(7) ? null : reader.GetInt64(7));
}
