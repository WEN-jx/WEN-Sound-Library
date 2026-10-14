namespace WENSoundLibrary.Core.Tests;

/// <summary>
/// 测试用临时数据库：每个测试一个独立临时目录（路径由调用方决定，施工单硬性要求 2）。
/// </summary>
public sealed class TestDatabase : IDisposable
{
    private bool _disposed;

    private TestDatabase(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        DatabasePath = Path.Combine(root, "library.db");
    }

    public string Root { get; }

    public string DatabasePath { get; }

    public static TestDatabase Create()
        => new(Path.Combine(Path.GetTempPath(), "wensl-tests-" + Guid.CreateVersion7().ToString("N")));

    /// <summary>打开并完成迁移的数据库（使用仓库内真实迁移目录）。</summary>
    public SqliteDatabase Open() => SqliteDatabase.OpenAsync(DatabasePath).GetAwaiter().GetResult();

    /// <summary>异步打开（可指定迁移目录，供 checksum 篡改测试使用独立副本）。</summary>
    public Task<SqliteDatabase> OpenAsync(string? migrationsDirectory = null, CancellationToken ct = default)
        => SqliteDatabase.OpenAsync(DatabasePath, migrationsDirectory, ct);

    public SqliteConnection OpenRawConnection()
    {
        var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        return connection;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结果。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }
}
