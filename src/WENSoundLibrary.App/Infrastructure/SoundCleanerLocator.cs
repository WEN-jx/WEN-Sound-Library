using System.IO;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// Sound Cleaner 数据库定位：优先使用本机已知数据目录，找不到时由调用方让用户手选。
/// 只负责定位，绝不创建/修改源库。
/// </summary>
public static class SoundCleanerLocator
{
    public const string DatabaseFileName = "wensoundcleaner.db";

    public static string? FindDatabase()
    {
        foreach (var candidate in Candidates())
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // 忽略非法候选路径，继续找下一个。
            }
        }

        return null;
    }

    public static string? FindDataDirectory()
    {
        var database = FindDatabase();
        return database is null ? null : Path.GetDirectoryName(database);
    }

    private static IEnumerable<string> Candidates()
    {
        // 用户当前机器上的实际安装位置（只读）。
        yield return Path.Combine(@"E:\WEN Sound Cleaner Data", "Database", DatabaseFileName);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            yield return Path.Combine(local, "WEN Sound Cleaner Data", "Database", DatabaseFileName);
            yield return Path.Combine(local, "WEN Sound Cleaner", "Database", DatabaseFileName);
        }

        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(roaming))
        {
            yield return Path.Combine(roaming, "WEN Sound Cleaner Data", "Database", DatabaseFileName);
            yield return Path.Combine(roaming, "WEN Sound Cleaner", "Database", DatabaseFileName);
        }
    }
}
