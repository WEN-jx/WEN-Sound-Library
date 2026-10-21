namespace WENSoundLibrary.Core.Rename;

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

/// <summary>
/// 安全重命名引擎（开发单 §3.6 / ARCHITECTURE §5）。
/// 铁律：显示名称与物理文件名分离；预览零副作用；物理改名执行前二次校验冲突；
/// 每步写 rename_history 与 operation_log；失败可恢复（UndoBatchAsync）。
/// </summary>
public sealed class RenameEngine : IRenameEngine
{
    /// <summary>operation_log.kind：重命名（对齐 Platform OperationType.Rename=3）。</summary>
    public const int OperationKindRename = 3;

    private const int StatusStarted = 0;
    private const int StatusSuccess = 1;
    private const int StatusFailed = 2;
    private const int StatusPartial = 3;

    private static readonly Regex TokenRegex = new(@"\{(name|index|date|category|ext)(?::[^}]*)?\}", RegexOptions.Compiled);

    private readonly IDatabase _db;
    private readonly AudioFileRepository _files;
    private readonly MetadataRepository _meta;
    private readonly HistoryRepository _history;
    private readonly Clock _clock;
    private readonly IAppLog _log;

    public RenameEngine(IDatabase database, Clock? clock = null, IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _db = database;
        _files = new AudioFileRepository(database);
        _meta = new MetadataRepository(database);
        _history = new HistoryRepository(database);
        _clock = clock ?? Clock.System;
        _log = log ?? NullAppLog.Instance;
    }

    // ---------------- 预览（零副作用） ----------------

    public RenamePreview Preview(IReadOnlyList<RenameInput> inputs, RenameRule rule)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(rule);
        return PreviewCore(inputs, rule, explicitNames: null);
    }

    public RenamePreview PreviewNamed(IReadOnlyList<RenameTarget> targets, bool changePhysicalFile)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var inputs = targets.Select(t => new RenameInput(t.AudioFileId, string.Empty)).ToList();
        var explicitNames = targets.ToDictionary(t => t.AudioFileId, t => t.NewBaseName, StringComparer.Ordinal);
        return PreviewCore(
            inputs,
            new RenameRule("UCS", ChangePhysicalFile: changePhysicalFile),
            explicitNames);
    }

    private RenamePreview PreviewCore(
        IReadOnlyList<RenameInput> inputs,
        RenameRule rule,
        IReadOnlyDictionary<string, string>? explicitNames)
    {
        var rows = _meta.GetRenameContextsAsync(inputs.Select(i => i.AudioFileId).ToArray(), CancellationToken.None)
            .GetAwaiter().GetResult();
        var byId = rows.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var warnings = new List<string>();
        var conflicts = new List<string>();
        var items = new List<RenamePlanItem>();

        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            if (!byId.TryGetValue(input.AudioFileId, out var row))
            {
                conflicts.Add($"{input.CurrentFileName}：记录不存在（可能已被移除）");
                continue;
            }

            var baseName = explicitNames is not null && explicitNames.TryGetValue(input.AudioFileId, out var explicitName)
                ? explicitName
                : Render(rule, row, i);
            if (!rule.ChangePhysicalFile)
            {
                // 仅显示名：不含扩展名。
                var display = Sanitize(baseName, withExtension: false);
                if (display.Length == 0)
                {
                    conflicts.Add($"{row.FileName}：渲染结果为空");
                    continue;
                }

                if (string.Equals(display, row.DisplayName ?? string.Empty, StringComparison.Ordinal))
                {
                    conflicts.Add($"{row.FileName}：显示名无需变更");
                    continue;
                }

                items.Add(new RenamePlanItem(row.Id, row.FileName, display, null, false, false, null));
                continue;
            }

            var newFileName = Sanitize(baseName, withExtension: true);
            if (newFileName.Length == 0 || newFileName == ".")
            {
                conflicts.Add($"{row.FileName}：渲染结果为空");
                continue;
            }

            if (!newFileName.EndsWith(row.Extension, StringComparison.OrdinalIgnoreCase))
            {
                newFileName += row.Extension;
            }

            var reason = CheckConflict(row, newFileName);
            var newPath = Path.Combine(Path.GetDirectoryName(row.Path)!, newFileName);
            items.Add(new RenamePlanItem(
                row.Id, row.FileName, newFileName, newPath, true,
                reason is not null, reason));
            if (reason is not null)
            {
                conflicts.Add($"{row.FileName} → {newFileName}：{reason}");
            }
        }

        // 清单内重名：整组标记（含第一个），避免"先到先得"的隐蔽行为。
        var dupGroups = items
            .Where(x => x.IsPhysical)
            .GroupBy(x => Path.Combine(Path.GetDirectoryName(x.NewPath ?? string.Empty) ?? string.Empty, x.NewFileName),
                StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        foreach (var group in dupGroups)
        {
            foreach (var dup in group)
            {
                var idx = items.IndexOf(dup);
                items[idx] = dup with
                {
                    HasConflict = true,
                    ConflictReason = $"清单内 {group.Count()} 项重名",
                };
            }

            conflicts.Add($"{Path.GetFileName(group.Key)}：清单内 {group.Count()} 项重名");
        }

        if (items.Any(x => x.HasConflict))
        {
            warnings.Add("存在冲突条目：执行前必须解决，否则冲突项将被跳过。");
        }

        return new RenamePreview(items, conflicts, warnings);
    }

    private static string? CheckConflict(RenameContextRow row, string newFileName)
    {
        if (string.Equals(newFileName, row.FileName, StringComparison.OrdinalIgnoreCase))
        {
            return "与当前文件名相同（无需变更）";
        }

        var newPath = Path.Combine(Path.GetDirectoryName(row.Path)!, newFileName);

        // 跨卷判定：物理改名只允许同盘（File.Move 跨卷实际是复制+删除，超出安全边界）。
        if (!string.Equals(Path.GetPathRoot(newPath), Path.GetPathRoot(row.Path), StringComparison.OrdinalIgnoreCase))
        {
            return "跨磁盘重命名不被允许（物理整理请提交 Cleaner）";
        }

        if (File.Exists(newPath))
        {
            return "目标路径已存在同名文件";
        }

        return null;
    }

    private static string Render(RenameRule rule, RenameContextRow row, int ordinal)
    {
        var local = DateTimeOffset.FromUnixTimeMilliseconds(row.ModifiedTimeMs).ToLocalTime();
        return TokenRegex.Replace(rule.Pattern ?? string.Empty, match =>
        {
            var token = match.Value;
            var arg = token.Contains(':') ? token[(token.IndexOf(':') + 1)..^1] : null;
            var name = token[1..^1].Split(':')[0];
            if (name == "index")
            {
                // {index:N} 的 N 优先于规则默认 IndexPadding。
                var padding = int.TryParse(arg, out var n) ? Math.Max(1, n) : Math.Max(1, rule.IndexPadding);
                return (rule.StartIndex + ordinal).ToString(new string('0', padding));
            }

            return name switch
            {
                "name" => BaseName(row),
                "date" => arg is null ? local.ToString("yyyyMMdd") : local.ToString(arg),
                "category" => row.CategoryName ?? "uncategorized",
                "ext" => row.Extension.TrimStart('.'),
                _ => token,
            };
        });
    }

    private static string BaseName(RenameContextRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.DisplayName))
        {
            var d = row.DisplayName!;
            var stripped = Path.GetFileNameWithoutExtension(d);
            return string.IsNullOrEmpty(stripped) ? d : stripped;
        }

        return Path.GetFileNameWithoutExtension(row.FileName) ?? row.FileName;
    }

    private static string Sanitize(string name, bool withExtension)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 || c == '?' ? '_' : c);
        }

        var text = sb.ToString().Trim().Trim('.', ' ');
        return withExtension ? text : text;
    }

    // ---------------- 执行 ----------------

    public async Task<RenameOutcome> ExecuteAsync(RenamePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var startedAt = _clock.UtcNowMs();
        var operationId = Ids.NewId();
        await _history.InsertOperationAsync(new OperationLogRecord(
            operationId, OperationKindRename, StatusStarted,
            JsonSerializer.Serialize(new { plan.BatchId, plan.LibraryId, plan.ChangePhysicalFile, plan.Pattern }),
            startedAt, null, null), ct);

        var failures = new List<RenameFailure>();
        var succeeded = 0;

        foreach (var item in plan.Items)
        {
            if (item.HasConflict)
            {
                failures.Add(new RenameFailure(item.AudioFileId, item.NewFileName, "预览标记冲突，已跳过"));
                continue;
            }

            try
            {
                if (!plan.ChangePhysicalFile)
                {
                    await ApplyDisplayRenameAsync(plan, item, ct);
                }
                else
                {
                    await ApplyPhysicalRenameAsync(plan, item, ct);
                }

                succeeded++;
            }
            catch (Exception ex)
            {
                _log.Warn($"rename failed: {item.OldFileName} -> {item.NewFileName}: {ex.Message}");
                failures.Add(new RenameFailure(item.AudioFileId, item.NewFileName, ex.Message));
                await RecordFailureAsync(plan, item, ex.Message, ct);
            }
        }

        var finishedAt = _clock.UtcNowMs();
        var opStatus = failures.Count == 0 ? StatusSuccess
            : succeeded == 0 ? StatusFailed : StatusPartial;
        await _history.FinishOperationAsync(
            operationId, opStatus,
            JsonSerializer.Serialize(new { succeeded, failed = failures.Count }), finishedAt, ct);
        return new RenameOutcome(succeeded, failures.Count, failures);
    }

    private async Task RecordFailureAsync(RenamePlan plan, RenamePlanItem item, string error, CancellationToken ct)
    {
        // 失败也留痕（开发单 §3.6：记录操作历史、失败后可恢复）：原路径从当前库内状态取。
        string oldPath;
        try
        {
            var current = await _files.GetByIdAsync(item.AudioFileId, ct);
            oldPath = current?.Path ?? item.OldFileName;
        }
        catch
        {
            oldPath = item.OldFileName;
        }

        try
        {
            await _history.InsertRenameAsync(new RenameHistoryEntry(
                Ids.NewId(), item.AudioFileId, plan.BatchId,
                JsonSerializer.Serialize(new { physical = plan.ChangePhysicalFile, rule = plan.Pattern, failed = true }),
                oldPath, item.NewPath ?? "(none)", item.OldFileName, item.NewFileName,
                RenameStatus.Failed, error, _clock.UtcNowMs(), null), ct);
        }
        catch (Exception ex)
        {
            _log.Warn($"record rename failure failed: {ex.Message}");
        }
    }

    private async Task ApplyDisplayRenameAsync(RenamePlan plan, RenamePlanItem item, CancellationToken ct)
    {
        await _db.InTransactionAsync(async (conn, tx) =>
        {
            await _meta.SetDisplayNameTxAsync(item.AudioFileId, item.NewFileName, MetaSource.User, _clock.UtcNowMs(), tx, ct);
            await _files.RefreshFtsAsync(item.AudioFileId, tx, ct);
            await HistoryRepository.InsertRenameAsync(new RenameHistoryEntry(
                Ids.NewId(), item.AudioFileId, plan.BatchId,
                JsonSerializer.Serialize(new { physical = false, oldFileName = item.OldFileName, rule = plan.Pattern }),
                OldPath: "(display)", NewPath: "(display)",
                item.OldFileName, item.NewFileName,
                RenameStatus.Applied, null, _clock.UtcNowMs(), null), tx, ct);
            return true;
        }, ct);
    }

    private async Task ApplyPhysicalRenameAsync(RenamePlan plan, RenamePlanItem item, CancellationToken ct)
    {
        // 执行前二次校验：预览之后世界可能已变。
        var current = await _files.GetByIdAsync(item.AudioFileId, ct)
            ?? throw new InvalidOperationException($"记录不存在：{item.AudioFileId}");
        var oldPath = current.Path;
        var newPath = item.NewPath!;
        var newFileName = item.NewFileName;

        // The preview is a snapshot; never move a different file if its path changed
        // between preview and execution (for example after a rescan or Cleaner task).
        if (!string.Equals(Path.GetFileName(oldPath), item.OldFileName, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(oldPath), Path.GetDirectoryName(newPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("文件位置自预览后已变化，请重新预览并确认。");
        }

        if (File.Exists(newPath))
        {
            throw new InvalidOperationException($"目标已存在：{newPath}");
        }

        if (!string.Equals(Path.GetPathRoot(newPath), Path.GetPathRoot(oldPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("跨磁盘改名被拒绝");
        }

        var dir = Path.GetDirectoryName(newPath)!;
        if (!Directory.Exists(dir))
        {
            throw new InvalidOperationException($"目标目录不存在：{dir}");
        }

        File.Move(oldPath, newPath);

        try
        {
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                await _files.UpdatePathAsync(item.AudioFileId, newPath, newFileName,
                    Path.GetExtension(newPath), _clock.UtcNowMs(), tx, ct);
                await _files.RefreshFtsAsync(item.AudioFileId, tx, ct);
                await HistoryRepository.InsertRenameAsync(new RenameHistoryEntry(
                    Ids.NewId(), item.AudioFileId, plan.BatchId,
                    JsonSerializer.Serialize(new { physical = true, rule = plan.Pattern }),
                    oldPath, newPath, item.OldFileName, newFileName,
                    RenameStatus.Applied, null, _clock.UtcNowMs(), null), tx, ct);
                return true;
            }, ct);
        }
        catch
        {
            // 数据库失败：尝试把文件搬回，保证文件系统与数据库不长期不一致。
            try
            {
                if (File.Exists(newPath) && !File.Exists(oldPath))
                {
                    File.Move(newPath, oldPath);
                }
            }
            catch (Exception rollbackEx)
            {
                _log.Error($"rollback move failed: {rollbackEx.Message}");
            }

            throw;
        }
    }

    // ---------------- 回退 ----------------

    public async Task<RenameOutcome> UndoBatchAsync(string batchId, CancellationToken ct)
    {
        var applied = await _history.ListAppliedByBatchAsync(batchId, ct);
        var failures = new List<RenameFailure>();
        var succeeded = 0;
        var undoneAt = _clock.UtcNowMs();

        foreach (var entry in applied)
        {
            try
            {
                var physical = entry.OldPath != entry.NewPath;
                if (physical)
                {
                    if (!File.Exists(entry.NewPath))
                    {
                        throw new InvalidOperationException($"新文件不存在：{entry.NewPath}");
                    }

                    if (File.Exists(entry.OldPath))
                    {
                        throw new InvalidOperationException($"原路径已被占用：{entry.OldPath}");
                    }

                    File.Move(entry.NewPath, entry.OldPath);
                }

                await _db.InTransactionAsync(async (conn, tx) =>
                {
                    if (physical)
                    {
                        await _files.UpdatePathAsync(entry.AudioFileId, entry.OldPath, entry.OldFileName,
                            Path.GetExtension(entry.OldPath), _clock.UtcNowMs(), tx, ct);
                    }
                    else
                    {
                        // 显示名回退：old_file_name 记录的是回退目标（无旧显示名时清空）。
                        await _meta.SetDisplayNameTxAsync(entry.AudioFileId,
                            string.Equals(entry.OldFileName, entry.NewFileName, StringComparison.Ordinal) ? null : entry.OldFileName,
                            MetaSource.User, _clock.UtcNowMs(), tx, ct);
                    }

                    await _files.RefreshFtsAsync(entry.AudioFileId, tx, ct);
                    await HistoryRepository.MarkRenameUndoneAsync(entry.Id, undoneAt, tx, ct);
                    return true;
                }, ct);

                succeeded++;
            }
            catch (Exception ex)
            {
                _log.Warn($"undo rename failed {entry.Id}: {ex.Message}");
                failures.Add(new RenameFailure(entry.AudioFileId, entry.NewFileName, ex.Message));
            }
        }

        return new RenameOutcome(succeeded, failures.Count, failures);
    }
}
