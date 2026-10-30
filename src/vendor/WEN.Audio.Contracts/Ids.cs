using System.Globalization;
using System.Text;

namespace WEN.Audio.Contracts;

/// <summary>
/// Platform 资产实例身份（路径无关）。UUIDv7 字符串表示：全局唯一、时间有序、免协调生成。
/// 文件移动、重命名、文件夹调整、硬盘迁移均不改变 Asset ID（宪法 1.4）。
/// </summary>
public readonly record struct AssetId : IEquatable<AssetId>
{
    public const string Prefix = "asset";

    public string Value { get; }

    private AssetId(string value) => Value = value;

    /// <summary>生成新的 Asset ID（UUIDv7，规范小写连字符形式）。</summary>
    public static AssetId New() => new(Guid.CreateVersion7().ToString("D"));

    public static AssetId Parse(string value)
    {
        if (!TryParse(value, out var id))
        {
            throw new FormatException($"Invalid AssetId: '{value}'.");
        }

        return id;
    }

    public static bool TryParse(string? value, out AssetId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith(Prefix + ":", StringComparison.Ordinal))
        {
            trimmed = trimmed[(Prefix.Length + 1)..];
        }

        if (!Guid.TryParseExact(trimmed, "D", out var guid) || guid == Guid.Empty)
        {
            return false;
        }

        id = new AssetId(guid.ToString("D"));
        return true;
    }

    /// <summary>带前缀的规范字符串形式：asset:&lt;uuid&gt;。用于日志与显示。</summary>
    public string ToPrefixedString() => $"{Prefix}:{Value}";

    public override string ToString() => Value;

    public bool Equals(AssetId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);
}

/// <summary>
/// 文件内容身份。格式：sha256:&lt;64位小写十六进制&gt;。
/// 相同内容 ⇒ 相同 Content ID；内容变化必须重新计算（宪法 4.2）。
/// </summary>
public readonly record struct ContentId : IEquatable<ContentId>
{
    public const string Scheme = "sha256";

    public string Value { get; }   // 不含 scheme 的 64 位十六进制

    private ContentId(string value) => Value = value;

    public static ContentId Parse(string value)
    {
        if (!TryParse(value, out var id))
        {
            throw new FormatException($"Invalid ContentId: '{value}'.");
        }

        return id;
    }

    public static bool TryParse(string? value, out ContentId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var hex = value.Trim();
        if (hex.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase))
        {
            hex = hex[(Scheme.Length + 1)..];
        }

        if (hex.Length != 64 || !IsLowerHex(hex))
        {
            return false;
        }

        id = new ContentId(hex);
        return true;
    }

    public static ContentId FromHash(string sha256Hex)
    {
        var hash = sha256Hex.Trim().ToLowerInvariant();
        if (hash.Length != 64 || !IsLowerHex(hash))
        {
            throw new FormatException("Expected 64 lowercase hex characters for a SHA-256 hash.");
        }

        return new ContentId(hash);
    }

    private static bool IsLowerHex(ReadOnlySpan<char> s)
    {
        foreach (var c in s)
        {
            var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    public string ToPrefixedString() => $"{Scheme}:{Value}";

    public override string ToString() => ToPrefixedString();

    public bool Equals(ContentId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);
}

/// <summary>
/// 物理文件身份（ADR-012）。一个 Asset 可以对应多个 FileId（同一内容的多个物理副本），
/// 文件移动或重命名时 FileId 保持不变——这是"重命名后不产生新资产"的关键锚点。
/// UUIDv7 字符串表示，不依赖路径、文件名或磁盘。
/// </summary>
public readonly record struct FileId : IEquatable<FileId>
{
    public const string Prefix = "file";

    public string Value { get; }

    private FileId(string value) => Value = value;

    public static FileId New() => new(Guid.CreateVersion7().ToString("D"));

    public static FileId Parse(string value)
    {
        if (!TryParse(value, out var id))
        {
            throw new FormatException($"Invalid FileId: '{value}'.");
        }

        return id;
    }

    public static bool TryParse(string? value, out FileId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith(Prefix + ":", StringComparison.Ordinal))
        {
            trimmed = trimmed[(Prefix.Length + 1)..];
        }

        if (!Guid.TryParseExact(trimmed, "D", out var guid) || guid == Guid.Empty)
        {
            return false;
        }

        id = new FileId(guid.ToString("D"));
        return true;
    }

    public string ToPrefixedString() => $"{Prefix}:{Value}";

    public override string ToString() => Value;

    public bool Equals(FileId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);
}

/// <summary>
/// 文件位置身份（ADR-012）。一次"某个文件处于某条路径"的事实就是一个 LocationId。
/// 文件迁移后产生新的 LocationId，旧位置保留为历史行，因此"当前位置"与"曾经在哪"可区分。
/// 路径本身不是身份——同名路径换了文件，LocationId 不应复用。
/// </summary>
public readonly record struct LocationId : IEquatable<LocationId>
{
    public const string Prefix = "loc";

    public string Value { get; }

    private LocationId(string value) => Value = value;

    public static LocationId New() => new(Guid.CreateVersion7().ToString("D"));

    public static LocationId Parse(string value)
    {
        if (!TryParse(value, out var id))
        {
            throw new FormatException($"Invalid LocationId: '{value}'.");
        }

        return id;
    }

    public static bool TryParse(string? value, out LocationId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith(Prefix + ":", StringComparison.Ordinal))
        {
            trimmed = trimmed[(Prefix.Length + 1)..];
        }

        if (!Guid.TryParseExact(trimmed, "D", out var guid) || guid == Guid.Empty)
        {
            return false;
        }

        id = new LocationId(guid.ToString("D"));
        return true;
    }

    public string ToPrefixedString() => $"{Prefix}:{Value}";

    public override string ToString() => Value;

    public bool Equals(LocationId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);
}

/// <summary>一次实际操作的身份（可能跨多个资产）。</summary>
public readonly record struct OperationId
{
    public string Value { get; }

    private OperationId(string value) => Value = value;

    public static OperationId New() => new(Guid.CreateVersion7().ToString("D"));
    public static OperationId Parse(string value) => new(Guid.Parse(value).ToString("D"));
    public override string ToString() => Value;
}

/// <summary>跨应用任务的身份。</summary>
public readonly record struct TaskId
{
    public string Value { get; }

    private TaskId(string value) => Value = value;

    public static TaskId New() => new(Guid.CreateVersion7().ToString("D"));
    public static TaskId Parse(string value) => new(Guid.Parse(value).ToString("D"));
    public override string ToString() => Value;
}

/// <summary>事件身份（生产者生成，全局唯一）。</summary>
public readonly record struct EventId
{
    public string Value { get; }

    private EventId(string value) => Value = value;

    public static EventId New() => new(Guid.CreateVersion7().ToString("D"));
    public static EventId Parse(string value) => new(Guid.Parse(value).ToString("D"));
    public override string ToString() => Value;
}

/// <summary>应用身份（稳定字符串，如 "wen.sound-cleaner"）。</summary>
public readonly record struct ApplicationId
{
    public string Value { get; }

    private ApplicationId(string value) => Value = value;

    public static ApplicationId Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new FormatException("ApplicationId cannot be empty.");
        }

        return new ApplicationId(value.Trim());
    }

    public override string ToString() => Value;
}

/// <summary>UTC 时间助手：全平台统一序列化为 ISO-8601 毫秒精度 ("O" 截断到毫秒)。</summary>
public static class PlatformClock
{
    public static DateTimeOffset Now() => DateTimeOffset.UtcNow;

    /// <summary>与 Cleaner 的 SqliteTime 约定对齐：yyyy-MM-ddTHH:mm:ss.fffZ。</summary>
    public static string Format(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture) + "Z";

    public static string NowText() => Format(Now());
}
