using System.IO;
using System.Text;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>迁移结果（成功时带新根目录与旧目录说明，失败时带可读原因）。</summary>
public sealed record DataRootMigrationOutcome(bool Success, string Message, string? NewRoot = null)
{
    public static DataRootMigrationOutcome Fail(string message) => new(false, message);
}

/// <summary>
/// 数据目录搬迁（V9）：把 SQLite 库与日志复制到新位置，然后切换指针。
///
/// 关键点：数据库是用 <c>VACUUM INTO</c> 生成的一致快照，不是直接复制文件——
/// 这样即使有未落盘的 WAL 内容也不会漏，也不用先关库。旧目录里的文件原样保留，
/// 相当于顺手留了一份完整备份，确认新位置能用后由用户自行删除。
/// </summary>
public static class DataRootMigrator
{
    /// <summary>
    /// 把当前数据搬迁到 <paramref name="targetRoot"/>。
    /// 调用方负责在成功后重启应用（目录已切换，运行中的连接仍指向旧库）。
    /// </summary>
    public static async Task<DataRootMigrationOutcome> MigrateAsync(
        AppHost host,
        string targetRoot,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        string target;
        string current;
        try
        {
            target = Path.GetFullPath(targetRoot.Trim());
            current = Path.GetFullPath(host.RootDirectory);
        }
        catch (Exception ex)
        {
            return DataRootMigrationOutcome.Fail($"路径无效：{ex.Message}");
        }

        if (string.Equals(target, current, StringComparison.OrdinalIgnoreCase))
        {
            return DataRootMigrationOutcome.Fail("新位置与当前位置相同，无需搬迁。");
        }

        // 互为父子目录会导致复制时递归自我复制，直接拒绝。
        if (IsUnder(target, current) || IsUnder(current, target))
        {
            return DataRootMigrationOutcome.Fail("新位置不能是当前数据目录的子目录，也不能是它的上级目录。请另选一个独立文件夹。");
        }

        var targetData = DataRootLocator.DataDirectoryOf(target);
        var targetLogs = DataRootLocator.LogsDirectoryOf(target);
        var targetDb = DataRootLocator.DatabaseOf(target);

        try
        {
            if (File.Exists(targetDb))
            {
                return DataRootMigrationOutcome.Fail(
                    $"目标目录里已经有一个素材库：\n{targetDb}\n\n请换一个空文件夹，或先在该目录里把旧库改名。");
            }

            progress?.Report("检查目标位置…");
            Directory.CreateDirectory(targetData);
            Directory.CreateDirectory(targetLogs);

            if (!IsWritable(targetData))
            {
                return DataRootMigrationOutcome.Fail("目标目录不可写入（权限不足或被安全软件拦截）。");
            }

            var needed = Math.Max(new FileInfo(host.DatabasePath).Length, 1) + (64L * 1024 * 1024);
            var free = FreeSpaceOf(target);
            if (free is long available && available < needed)
            {
                return DataRootMigrationOutcome.Fail(
                    $"目标磁盘可用空间不足：需要约 {DataRootLocator.FormatSize(needed)}，当前只有 {DataRootLocator.FormatSize(available)}。");
            }

            progress?.Report("生成数据库快照…");
            await using (var cmd = host.Database.Connection.CreateCommand())
            {
                cmd.CommandText = $"VACUUM INTO '{Escape(targetDb)}'";
                await cmd.ExecuteNonQueryAsync(ct);
            }

            if (!File.Exists(targetDb) || new FileInfo(targetDb).Length == 0)
            {
                return DataRootMigrationOutcome.Fail("数据库快照生成失败（目标文件为空）。");
            }

            progress?.Report("复制日志…");
            CopyDirectory(host.LogsDirectory, targetLogs, ct);

            progress?.Report("切换数据位置…");
            DataRootLocator.WritePointer(target);

            var oldNote = string.Equals(current, DataRootLocator.DefaultRoot, StringComparison.OrdinalIgnoreCase)
                ? "旧目录中的文件已保留，确认新位置正常后可自行删除。"
                : $"旧目录 {current} 中的文件已保留，确认无误后可自行删除。";

            return new DataRootMigrationOutcome(
                true,
                $"数据已搬迁到：\n{target}\n\n{oldNote}\n需要重启应用后生效。",
                target);
        }
        catch (OperationCanceledException)
        {
            return DataRootMigrationOutcome.Fail("已取消。");
        }
        catch (Exception ex)
        {
            // 失败时不留半成品指针：清掉可能生成了一半的快照文件。
            TryDelete(targetDb);
            return DataRootMigrationOutcome.Fail($"搬迁失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 直接切到一个已存在素材库的目录（不复制、不迁移）。当前数据保持原样。
    /// </summary>
    public static DataRootMigrationOutcome UseExisting(string currentRoot, string targetRoot)
    {
        string target;
        string current;
        try
        {
            target = Path.GetFullPath(targetRoot.Trim());
            current = Path.GetFullPath(currentRoot.Trim());
        }
        catch (Exception ex)
        {
            return DataRootMigrationOutcome.Fail($"路径无效：{ex.Message}");
        }

        if (string.Equals(target, current, StringComparison.OrdinalIgnoreCase))
        {
            return DataRootMigrationOutcome.Fail("新位置与当前位置相同。");
        }

        var db = DataRootLocator.DatabaseOf(target);
        if (!File.Exists(db))
        {
            return DataRootMigrationOutcome.Fail($"该目录里没有素材库：\n{db}");
        }

        try
        {
            DataRootLocator.WritePointer(target);
            return new DataRootMigrationOutcome(
                true,
                $"已切换到这个素材库：\n{target}\n\n当前数据仍保留在 {current}，不会被删除。\n需要重启应用后生效。",
                target);
        }
        catch (Exception ex)
        {
            return DataRootMigrationOutcome.Fail($"切换失败：{ex.Message}");
        }
    }

    /// <summary>把数据搬回默认目录（%LOCALAPPDATA%\WEN Sound Library）。</summary>
    public static Task<DataRootMigrationOutcome> ResetToDefaultAsync(
        AppHost host,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
        => MigrateAsync(host, DataRootLocator.DefaultRoot, progress, ct);

    /// <summary>清空日志目录，返回删除的字节数。</summary>
    public static long ClearLogs(string root)
    {
        var logs = DataRootLocator.LogsDirectoryOf(root);
        if (!Directory.Exists(logs))
        {
            return 0;
        }

        long freed = 0;
        foreach (var file in new DirectoryInfo(logs).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            try
            {
                freed += file.Length;
                file.Delete();
            }
            catch
            {
                // 正在写的那个文件删不掉，跳过即可。
            }
        }

        return freed;
    }

    private static bool IsWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".wensl-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok", Encoding.UTF8);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long? FreeSpaceOf(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsUnder(string candidate, string parent)
    {
        var normalizedParent = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                               + Path.DirectorySeparatorChar;
        return candidate.StartsWith(normalizedParent, StringComparison.OrdinalIgnoreCase);
    }

    private static string Escape(string path) => path.Replace("'", "''");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 忽略
        }
    }

    private static void CopyDirectory(string source, string target, CancellationToken ct)
    {
        if (!Directory.Exists(source))
        {
            return;
        }

        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            try
            {
                File.Copy(file, destination, overwrite: true);
            }
            catch (IOException)
            {
                // 单个日志文件被占用不影响整体搬迁。
            }
            catch (UnauthorizedAccessException)
            {
                // 同上
            }
        }
    }
}
