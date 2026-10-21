namespace WENSoundLibrary.Core.Rename;

using WENSoundLibrary.Core.Models;

/// <summary>重命名规则（显示名与物理名分离：开发单 §3.6）。</summary>
public sealed record RenameRule(
    string Pattern,
    int StartIndex = 1,
    int IndexPadding = 2,
    string? DateFormat = null,
    bool LowerCaseExtension = true,
    bool ChangePhysicalFile = false)   // false = 仅改显示名；true = 物理重命名（需确认）
{
    public static readonly RenameRule DisplayNameOnly = new("", ChangePhysicalFile: false);
}

public sealed record RenameInput(string AudioFileId, string CurrentFileName);

/// <summary>
/// 逐文件显式目标名（不含扩展名）。用于 UCS 命名等“每个文件名称都不同”的场景；
/// 仍然复用 RenameEngine 的冲突检查、历史与回退能力。
/// </summary>
public sealed record RenameTarget(string AudioFileId, string NewBaseName);

/// <summary>执行前预览（development order §3.6/§十：先预览、查冲突、确认后执行）。</summary>
public sealed record RenamePreview(
    IReadOnlyList<RenamePlanItem> Items,
    IReadOnlyList<string> Conflicts,
    IReadOnlyList<string> Warnings);

public sealed record RenamePlanItem(
    string AudioFileId,
    string OldFileName,
    string NewFileName,
    string? NewPath,
    bool IsPhysical,
    bool HasConflict,
    string? ConflictReason);

/// <summary>用户确认后的执行计划（PlanId 用于历史与回退）。</summary>
public sealed record RenamePlan(
    string BatchId,
    string LibraryId,
    bool ChangePhysicalFile,
    string Pattern,
    IReadOnlyList<RenamePlanItem> Items,
    string ConfirmedBy);

public sealed record RenameOutcome(
    int Succeeded,
    int Failed,
    IReadOnlyList<RenameFailure> Failures);

public sealed record RenameFailure(string AudioFileId, string NewFileName, string Error);

public interface IRenameEngine
{
    RenamePreview Preview(IReadOnlyList<RenameInput> inputs, RenameRule rule);

    /// <summary>按逐文件目标名预览（UCS 命名等）；目标名不含扩展名。</summary>
    RenamePreview PreviewNamed(IReadOnlyList<RenameTarget> targets, bool changePhysicalFile);

    Task<RenameOutcome> ExecuteAsync(RenamePlan plan, CancellationToken ct);
    Task<RenameOutcome> UndoBatchAsync(string batchId, CancellationToken ct);
}
