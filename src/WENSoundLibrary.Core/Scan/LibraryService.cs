using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.Core.Scan;

/// <summary>
/// 音效库管理服务（开发单 §3.1）：
/// AddLibraryAsync（路径合法校验、卷 ID 解析、根路径去重、可空 Name 默认目录名）；
/// RemoveLibraryAsync（is_removed=1，不删任何文件与记录，重新连接可恢复）；
/// ListLibrariesAsync / GetVolumeStatusAsync（Online/Offline + 缺失计数，只读语义）。
/// </summary>
public sealed class LibraryService
{
    private readonly IDatabase _database;
    private readonly LibraryRepository _libraries;
    private readonly AudioFileRepository _audioFiles;
    private readonly Func<string, bool> _isVolumeReady;
    private readonly Clock _clock;

    /// <param name="volumeProbe">卷在线探测委托（可注入以便测试；默认 DriveInfo.IsReady）。</param>
    public LibraryService(IDatabase database, Func<string, bool>? volumeProbe = null, Clock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _libraries = new LibraryRepository(database);
        _audioFiles = new AudioFileRepository(database);
        _isVolumeReady = volumeProbe ?? DefaultVolumeProbe;
        _clock = clock ?? Clock.System;
    }

    private static bool DefaultVolumeProbe(string root)
    {
        try
        {
            var driveRoot = Path.GetPathRoot(root);
            if (string.IsNullOrEmpty(driveRoot))
            {
                return false;
            }

            return new DriveInfo(driveRoot).IsReady;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>新增音效库。根路径已存在（未移除）→ 重复错误；曾移除 → 自动恢复（重新连接语义）。</summary>
    public async Task<Result<SoundLibrary>> AddLibraryAsync(string rootPath, string? name = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return Result<SoundLibrary>.Fail("LIBRARY_PATH_EMPTY", "音效库根路径不能为空。");
        }

        string fullPath;
        try
        {
            // 规范化：去尾部空白 + 全路径 + 去尾部目录分隔符（根盘符如 "E:\" 不受影响），
            // 保证同一目录的不同书写形式命中同一条 ux_libraries_root 记录。
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath.Trim()));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Result<SoundLibrary>.Fail("LIBRARY_PATH_INVALID", $"根路径不是合法路径：{ex.Message}");
        }

        if (!Path.IsPathFullyQualified(fullPath))
        {
            return Result<SoundLibrary>.Fail("LIBRARY_PATH_NOT_ROOTED", "根路径必须是绝对路径。");
        }

        if (!Directory.Exists(fullPath))
        {
            return Result<SoundLibrary>.Fail("LIBRARY_PATH_NOT_FOUND", $"根目录不存在：{fullPath}");
        }

        var existing = await _libraries.GetByRootPathAsync(fullPath, ct);
        if (existing is not null && !existing.IsRemoved)
        {
            return Result<SoundLibrary>.Fail("LIBRARY_DUPLICATE", $"根路径已添加为音效库：{existing.Name}（{existing.Id}）");
        }

        // 父子目录/重叠目录不能作为独立音效库：audio_files.path 与 folders.path 都是全局唯一，
        // 重叠库会让同一文件/文件夹归属冲突（扫描报 UNIQUE 约束失败）。
        // 在添加入口直接拒绝，并告诉用户用已有的哪个库即可。
        foreach (var other in await _libraries.ListActiveAsync(ct))
        {
            if (other.Id == existing?.Id)
            {
                continue;
            }

            if (IsSameOrUnder(fullPath, other.RootPath) || IsSameOrUnder(other.RootPath, fullPath))
            {
                return Result<SoundLibrary>.Fail(
                    "LIBRARY_OVERLAP",
                    $"该目录与已有音效库「{other.Name}」重叠（是它的子目录或包含它），不能重复添加；" +
                    $"请直接使用「{other.Name}」。");
            }
        }

        var now = _clock.UtcNowMs();
        var resolvedName = string.IsNullOrWhiteSpace(name)
            ? FallbackName(fullPath)
            : name.Trim();

        if (existing is not null)
        {
            // 重新连接恢复：仅清除移除标记，不动任何文件与音频记录。
            var restored = existing with
            {
                Name = resolvedName,
                IsRemoved = false,
                UpdatedAtMs = now,
            };
            await _libraries.UpdateAsync(restored, ct);
            return Result<SoundLibrary>.Ok(restored);
        }

        var library = new SoundLibrary(
            Id: Ids.NewId(),
            Name: resolvedName,
            RootPath: fullPath,
            VolumeId: ResolveVolumeId(fullPath),
            IsRemoved: false,
            CreatedAtMs: now,
            UpdatedAtMs: now,
            LastScanAtMs: null);
        await _libraries.InsertAsync(library, ct);
        return Result<SoundLibrary>.Ok(library);
    }

    /// <summary>
    /// 修改音效库显示名称（只改 libraries.name，不改磁盘目录、不移动任何音频素材）。
    /// 这是“库命名”的安全落点；物理文件夹重命名不在本方法职责内。
    /// </summary>
    public async Task<Result<SoundLibrary>> RenameLibraryAsync(string libraryId, string newName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        var trimmed = (newName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return Result<SoundLibrary>.Fail("LIBRARY_NAME_EMPTY", "音效库名称不能为空。");
        }

        var library = await _libraries.GetByIdAsync(libraryId, ct);
        if (library is null)
        {
            return Result<SoundLibrary>.Fail("LIBRARY_NOT_FOUND", $"音效库不存在：{libraryId}");
        }

        var updated = library with
        {
            Name = trimmed,
            UpdatedAtMs = _clock.UtcNowMs(),
        };
        var changed = await _libraries.UpdateAsync(updated, ct);
        return changed
            ? Result<SoundLibrary>.Ok(updated)
            : Result<SoundLibrary>.Fail("LIBRARY_RENAME_CONFLICT", $"音效库名称更新未生效：{libraryId}");
    }

    /// <summary>移除音效库（is_removed=1）：不删文件、不删记录；重新添加同名根路径即可恢复。</summary>
    public async Task<Result> RemoveLibraryAsync(string libraryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        var library = await _libraries.GetByIdAsync(libraryId, ct);
        if (library is null)
        {
            return Result.Fail("LIBRARY_NOT_FOUND", $"音效库不存在：{libraryId}");
        }

        if (library.IsRemoved)
        {
            return Result.Ok(); // 幂等
        }

        var updated = await _libraries.MarkRemovedAsync(libraryId, _clock.UtcNowMs(), ct);
        return updated
            ? Result.Ok()
            : Result.Fail("LIBRARY_REMOVE_CONFLICT", $"音效库状态并发变更，移除未生效：{libraryId}");
    }

    /// <summary>列出未移除的音效库（导航树/管理界面用）。</summary>
    public async Task<IReadOnlyList<SoundLibrary>> ListLibrariesAsync(CancellationToken ct = default)
        => await _libraries.ListActiveAsync(ct);

    /// <summary>卷状态查询（只读语义）：卷 Online/Offline + 缺失计数。</summary>
    public async Task<Result<VolumeVerifyResult>> GetVolumeStatusAsync(string libraryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        var library = await _libraries.GetByIdAsync(libraryId, ct);
        if (library is null)
        {
            return Result<VolumeVerifyResult>.Fail("LIBRARY_NOT_FOUND", $"音效库不存在：{libraryId}");
        }

        var online = IsVolumeReady(library.RootPath);
        var missing = await _audioFiles.CountMissingAsync(library.Id, ct);
        return Result<VolumeVerifyResult>.Ok(new VolumeVerifyResult(library.Id, online, missing));
    }

    private bool IsVolumeReady(string root)
    {
        try
        {
            return _isVolumeReady(root);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or PlatformNotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>卷 ID：就绪时取盘符根（如 "E:\"），离线/异常时返回 null（不做猜测）。</summary>
    private static string? ResolveVolumeId(string fullPath)
    {
        try
        {
            var driveRoot = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(driveRoot))
            {
                return null;
            }

            return new DriveInfo(driveRoot).IsReady ? driveRoot : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static string FallbackName(string fullPath)
    {
        var trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var leaf = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(leaf) ? fullPath : leaf;
    }

    /// <summary>path 是否等于 root 或位于 root 之下（Windows 路径大小写不敏感）。</summary>
    private static bool IsSameOrUnder(string path, string root)
    {
        try
        {
            var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (string.Equals(p, r, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var prefix = r.EndsWith(Path.DirectorySeparatorChar) ? r : r + Path.DirectorySeparatorChar;
            return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
