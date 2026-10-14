using Microsoft.Data.Sqlite;

namespace WENSoundLibrary.Core.Data;

/// <summary>应用设置（app_settings KV 表）仓储。</summary>
public sealed class SettingsRepository
{
    private readonly IDatabase _database;

    public SettingsRepository(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task SetAsync(string key, string value, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText =
            "INSERT INTO app_settings (key, value) VALUES ($k, $v) " +
            "ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> DeleteAsync(string key, CancellationToken ct)
    {
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "DELETE FROM app_settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task SetManyAsync(IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return;
        }

        await _database.InTransactionAsync(async (conn, tx) =>
        {
            foreach (var (key, value) in values)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT INTO app_settings (key, value) VALUES ($k, $v) " +
                    "ON CONFLICT(key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$v", value);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            return true;
        }, ct);
    }

    /// <summary>读取全部设置（UI 偏好规模有界，非音频文件量级）。</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var cmd = _database.Connection.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM app_settings ORDER BY key";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result[reader.GetString(0)] = reader.GetString(1);
        }

        return result;
    }
}
