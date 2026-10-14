using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;

namespace WENSoundLibrary.Integration.Tests.Scan;

/// <summary>
/// 扫描集成测试辅助（SYNTHETIC DATA）：每个用例一个独立临时目录 + 真实迁移后的 SQLite 库。
/// </summary>
internal sealed class ScanTestHarness : IDisposable
{
    private ScanTestHarness(string root)
    {
        Root = root;
        LibraryRoot = Path.Combine(root, "library");
        Directory.CreateDirectory(LibraryRoot);
    }

    public string Root { get; }

    /// <summary>音效库根目录（被测扫描目标）。</summary>
    public string LibraryRoot { get; }

    public static ScanTestHarness Create()
    {
        var root = Path.Combine(Path.GetTempPath(), "wensl-scan-tests-" + Guid.CreateVersion7().ToString("N"));
        return new ScanTestHarness(root);
    }

    /// <summary>打开并完成迁移的数据库（使用仓库内真实迁移目录）。</summary>
    public Task<SqliteDatabase> OpenDatabaseAsync(CancellationToken ct = default)
        => SqliteDatabase.OpenAsync(Path.Combine(Root, "library.db"), null, ct);

    public void Dispose()
    {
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
