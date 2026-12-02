using System.IO;
using System.Text;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// 数据根目录定位（V9）。
/// 默认放在 %LOCALAPPDATA%\WEN Sound Library，但用户可以在 设置 → 数据与信息 里
/// 改到任意磁盘（D:\、移动硬盘、NAS 映射盘等），不必占用系统盘。
///
/// 实现方式：默认目录里留一个指针文件 data-root.txt，里面只有一行目标路径。
/// 这样无论数据搬到哪，下次启动都能顺着指针找回去；指针文件本身只有几十字节。
/// 目标盘不在（移动硬盘没插）时自动退回默认目录，并把原因交给界面提示，绝不因此启动失败。
/// </summary>
public static class DataRootLocator
{
    public const string RootFolderName = "WEN Sound Library";
    public const string PointerFileName = "data-root.txt";

    /// <summary>
    /// 便携模式标记：exe 同目录放一个 portable.txt，数据就落在 exe 目录下的 Data\。
    /// 适合放 U 盘 / 移动硬盘带走，插到别的机器上不需要重新建库（前提是素材盘符一致或用相对结构）。
    /// </summary>
    public const string PortableMarkerName = "portable.txt";

    /// <summary>便携模式下的数据根目录（exe 同目录的 Data）。</summary>
    public static string PortableRoot => Path.Combine(AppContext.BaseDirectory, "Data");

    /// <summary>当前是否以便携模式启动。</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarkerName));

    /// <summary>默认根目录（同时是指针文件的固定存放位置）。</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), RootFolderName);

    /// <summary>指针文件路径——永远在默认目录，不随数据搬迁。</summary>
    public static string PointerPath => Path.Combine(DefaultRoot, PointerFileName);

    public static string DataDirectoryOf(string root) => Path.Combine(root, "data");

    public static string LogsDirectoryOf(string root) => Path.Combine(root, "logs");

    public static string DatabaseOf(string root) => Path.Combine(DataDirectoryOf(root), "library.db");

    /// <summary>
    /// 读取指针文件里记录的根目录；没有指针或内容非法时返回 null。
    /// </summary>
    public static string? ReadPointer()
    {
        try
        {
            if (!File.Exists(PointerPath))
            {
                return null;
            }

            var text = File.ReadAllText(PointerPath, Encoding.UTF8).Trim().Trim('\uFEFF');
            return string.IsNullOrWhiteSpace(text) ? null : Path.GetFullPath(text);
        }
        catch
        {
            // 指针文件读不了就当没设置过，走默认目录，不影响启动。
            return null;
        }
    }

    /// <summary>写入指针。传 null/空 表示恢复默认（直接删除指针文件）。</summary>
    public static void WritePointer(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) ||
            string.Equals(Path.GetFullPath(root), DefaultRoot, StringComparison.OrdinalIgnoreCase))
        {
            DeletePointer();
            return;
        }

        Directory.CreateDirectory(DefaultRoot);
        File.WriteAllText(PointerPath, Path.GetFullPath(root) + Environment.NewLine, new UTF8Encoding(false));
    }

    public static void DeletePointer()
    {
        try
        {
            if (File.Exists(PointerPath))
            {
                File.Delete(PointerPath);
            }
        }
        catch
        {
            // 删不掉不影响使用：下次仍指向同一目录。
        }
    }

    /// <summary>
    /// 解析本次启动实际使用的根目录。
    /// 优先级：命令行 --data-root= &gt; 便携标记 portable.txt（固定 exe 目录下 Data） &gt; 指针文件（须可用） &gt; 默认目录。
    /// </summary>
    /// <param name="cliOverride">命令行覆盖（测试部署用），可为 null。</param>
    /// <param name="notice">需要提示用户的情况（例如原目录所在磁盘未连接）。</param>
    public static string Resolve(string? cliOverride, out string? notice)
    {
        notice = null;

        if (!string.IsNullOrWhiteSpace(cliOverride))
        {
            return Path.GetFullPath(cliOverride.Trim());
        }

        // 便携模式优先于指针：U 盘里的 portable.txt 就是要"数据跟着 exe 走"，
        // 此时宿主机的指针（指向 C 盘）不该生效。
        if (IsPortable)
        {
            notice = $"便携模式：数据保存在 {PortableRoot}";
            return Path.GetFullPath(PortableRoot);
        }

        var pointer = ReadPointer();
        if (pointer is null || string.Equals(pointer, DefaultRoot, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultRoot;
        }

        // 目标目录存在，或至少库文件还在（目录被误删但文件仍可寻）才认为可用。
        if (Directory.Exists(pointer) || File.Exists(DatabaseOf(pointer)))
        {
            return pointer;
        }

        notice = $"原数据目录 {pointer} 当前不可用（磁盘未连接或目录已删除），本次已临时使用默认目录。";
        return DefaultRoot;
    }

    /// <summary>数据目录占用（数据库 / 日志 / 其他，单位字节）。</summary>
    public static (long Database, long Logs, long Total) MeasureUsage(string root)
    {
        var db = 0L;
        var logs = 0L;

        try
        {
            var dbPath = DatabaseOf(root);
            if (File.Exists(dbPath))
            {
                var info = new FileInfo(dbPath);
                db += info.Length;
            }
        }
        catch
        {
            // 统计失败按 0 处理
        }

        logs = DirectorySize(LogsDirectoryOf(root));
        var total = DirectorySize(root);
        return (db, logs, total > 0 ? total : db + logs);
    }

    private static long DirectorySize(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return 0;
            }

            return new DirectoryInfo(path)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f =>
                {
                    try { return f.Length; }
                    catch { return 0L; }
                });
        }
        catch
        {
            return 0L;
        }
    }

    /// <summary>把字节数格式化成 "128 MB" 这类短文字。</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }
}
