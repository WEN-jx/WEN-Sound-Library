namespace WENSoundLibrary.Core.Tags;

using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Common;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;

/// <summary>
/// 用户元数据服务（开发单 §3.5 / ARCHITECTURE §5/§6）：Library 权威写入方。
/// 单字段编辑带 MetaSource（默认 User；AI 建议必须显式 TagInput.Source=Ai，不得冒充用户确认）；
/// 收藏同事务维护反规范化副本；批量编辑逐文件独立事务、失败收集继续执行；
/// 分类 CRUD（重名拒绝、删除解除关联不删文件）；所有用户元数据变更触发 FTS 刷新。
/// </summary>
public sealed class MetadataService : IMetadataService
{
    /// <summary>operation_log.kind：用户元数据编辑（含批量编辑与标签/分类/收藏写入）。</summary>
    public const int OperationKindMetadataEdit = 1;

    /// <summary>operation_log.status：全部成功。</summary>
    public const int OperationStatusSuccess = 1;

    /// <summary>operation_log.status：部分成功（批量编辑收集到失败项）。</summary>
    public const int OperationStatusPartial = 2;

    private readonly AudioFileRepository _files;
    private readonly MetadataRepository _meta;
    private readonly HistoryRepository _history;
    private readonly Clock _clock;
    private readonly IAppLog _log;

    public MetadataService(IDatabase database, Clock? clock = null, IAppLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _files = new AudioFileRepository(database);
        _meta = new MetadataRepository(database);
        _history = new HistoryRepository(database);
        _clock = clock ?? Clock.System;
        _log = log ?? NullAppLog.Instance;
    }

    public Task<AudioFileDetails?> GetDetailsAsync(string audioFileId, CancellationToken ct)
        => _meta.GetDetailsAsync(audioFileId, ct);

    public Task SetTagsAsync(string audioFileId, IReadOnlyList<TagInput> tags, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return RunSingleEditAsync(audioFileId, async ct2 =>
        {
            // 标签来源显式携带（默认 User；AI 建议必须由调用方显式标注 Ai）。
            await _meta.SetTagsAsync(audioFileId, tags, ct2);
        }, ct);
    }

    public Task SetCategoryAsync(string audioFileId, string? categoryId, CancellationToken ct)
        => RunSingleEditAsync(audioFileId, async ct2 =>
        {
            if (categoryId is not null)
            {
                await EnsureCategoryExistsAsync(categoryId, ct2);
            }

            await _meta.SetCategoryAsync(audioFileId, categoryId, MetaSource.User, _clock.UtcNowMs(), ct2);
        }, ct);

    public Task SetDescriptionAsync(string audioFileId, string? description, CancellationToken ct)
        => RunSingleEditAsync(audioFileId, async ct2 =>
            await _meta.SetDescriptionAsync(audioFileId, description, MetaSource.User, _clock.UtcNowMs(), ct2), ct);

    public Task SetNotesAsync(string audioFileId, string? notes, CancellationToken ct)
        => RunSingleEditAsync(audioFileId, async ct2 =>
            await _meta.SetNotesAsync(audioFileId, notes, MetaSource.User, _clock.UtcNowMs(), ct2), ct);

    public Task SetFavoriteAsync(string audioFileId, bool favorite, CancellationToken ct)
        => RunSingleEditAsync(audioFileId, async ct2 =>
            await _meta.SetFavoriteAsync(audioFileId, favorite, _clock.UtcNowMs(), ct2), ct);

    public Task SetDisplayNameAsync(string audioFileId, string? displayName, CancellationToken ct)
        => RunSingleEditAsync(audioFileId, async ct2 =>
            await _meta.SetDisplayNameAsync(audioFileId, displayName, MetaSource.User, _clock.UtcNowMs(), ct2), ct);

    /// <summary>
    /// 批量编辑（施工单 B）：逐文件独立事务——单文件失败（不存在/FK 违约）只回滚该文件，
    /// 其余继续执行并收集失败；最后统一写 operation_log。用户数据优先级高于一切自动结果，
    /// 本服务是权威写入方（ARCHITECTURE §6）。
    /// </summary>
    public async Task<BatchEditResult> BatchEditAsync(IReadOnlyList<AudioFileFieldEdit> edits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edits);

        var startedAtMs = _clock.UtcNowMs();
        var succeeded = 0;
        var failures = new List<BatchEditFailure>();

        foreach (var edit in edits)
        {
            try
            {
                await _meta.ApplyEditAsync(edit, ct);
                succeeded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 该文件整体回滚（ApplyEditAsync 单事务），继续处理后续文件。
                failures.Add(new BatchEditFailure(edit.AudioFileId, ex.Message));
                _log.Warn($"批量编辑单文件失败（{edit.AudioFileId}）：{ex.Message}", ex);
            }
        }

        await WriteOperationLogAsync(
            OperationKindMetadataEdit,
            failures.Count == 0 ? OperationStatusSuccess : OperationStatusPartial,
            $"{{\"requested\":{edits.Count},\"succeeded\":{succeeded},\"failed\":{failures.Count}}}",
            startedAtMs,
            System.Text.Json.JsonSerializer.Serialize(failures),
            ct);

        return new BatchEditResult(edits.Count, succeeded, failures);
    }

    /// <summary>
    /// 整批单事务写入：所有编辑要么全部成功，要么全部回滚（库整理的一次性分类写入）。
    /// </summary>
    public async Task<BatchEditResult> BatchEditAtomicAsync(IReadOnlyList<AudioFileFieldEdit> edits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits.Count == 0)
        {
            return new BatchEditResult(0, 0, Array.Empty<BatchEditFailure>());
        }

        var startedAtMs = _clock.UtcNowMs();
        var applied = await _meta.ApplyEditsAsync(edits, ct);
        await WriteOperationLogAsync(
            OperationKindMetadataEdit,
            OperationStatusSuccess,
            $"{{\"requested\":{edits.Count},\"succeeded\":{applied},\"mode\":\"atomic\"}}",
            startedAtMs,
            null,
            ct);
        return new BatchEditResult(edits.Count, applied, Array.Empty<BatchEditFailure>());
    }

    public Task<IReadOnlyList<CategoryRecord>> ListCategoriesAsync(CancellationToken ct)
        => _meta.ListCategoriesAsync(ct);

    public async Task<string> CreateCategoryAsync(string name, string? ucsCatId, string? parentId, CancellationToken ct)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("分类名称不能为空。", nameof(name));
        }

        if (await _meta.CategoryNameExistsAsync(trimmed, excludeId: null, ct))
        {
            throw new InvalidOperationException($"分类名称已存在：{trimmed}");
        }

        if (parentId is not null && await _meta.GetCategoryAsync(parentId, ct) is null)
        {
            throw new InvalidOperationException($"父分类不存在：{parentId}");
        }

        var existing = await _meta.ListCategoriesAsync(ct);
        var category = new CategoryRecord(
            Common.Ids.NewId(),
            trimmed,
            string.IsNullOrWhiteSpace(ucsCatId) ? null : ucsCatId.Trim(),
            parentId,
            IsCustom: true,
            SortOrder: existing.Count,
            CreatedAtMs: _clock.UtcNowMs());
        await _meta.InsertCategoryAsync(category, ct);
        return category.Id;
    }

    public async Task RenameCategoryAsync(string categoryId, string newName, CancellationToken ct)
    {
        var trimmed = (newName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("分类名称不能为空。", nameof(newName));
        }

        if (await _meta.GetCategoryAsync(categoryId, ct) is null)
        {
            throw new InvalidOperationException($"分类不存在：{categoryId}");
        }

        if (await _meta.CategoryNameExistsAsync(trimmed, categoryId, ct))
        {
            throw new InvalidOperationException($"分类名称已存在：{trimmed}");
        }

        await _meta.UpdateCategoryNameAsync(categoryId, trimmed, ct);
    }

    /// <summary>删除分类 = 解除文件关联（category_id 置 NULL），绝不删除文件本身。</summary>
    public async Task DeleteCategoryAsync(string categoryId, CancellationToken ct)
    {
        if (await _meta.GetCategoryAsync(categoryId, ct) is null)
        {
            throw new InvalidOperationException($"分类不存在：{categoryId}");
        }

        await _meta.DeleteCategoryAsync(categoryId, _clock.UtcNowMs(), ct);
    }

    public Task<IReadOnlyList<TagRecord>> ListTagsAsync(CancellationToken ct)
        => _meta.ListTagsAsync(ct);

    /// <summary>
    /// 单字段编辑公共路径：文件存在校验（陈旧 id 是竞态而非编程错误，抛 InvalidOperationException）
    /// → 仓储写入（各自单事务，文本变更已由仓储刷新 FTS）→ operation_log 留痕。
    /// </summary>
    private async Task RunSingleEditAsync(string audioFileId, Func<CancellationToken, Task> write, CancellationToken ct)
    {
        await EnsureFileExistsAsync(audioFileId, ct);

        var startedAtMs = _clock.UtcNowMs();
        await write(ct);

        await WriteOperationLogAsync(
            OperationKindMetadataEdit,
            OperationStatusSuccess,
            $"{{\"audioFileId\":\"{EscapeJson(audioFileId)}\"}}",
            startedAtMs,
            null,
            ct);
    }

    private async Task EnsureFileExistsAsync(string audioFileId, CancellationToken ct)
    {
        if (await _files.GetByIdAsync(audioFileId, ct) is null)
        {
            throw new InvalidOperationException($"音频文件记录不存在：{audioFileId}");
        }
    }

    private async Task EnsureCategoryExistsAsync(string categoryId, CancellationToken ct)
    {
        if (await _meta.GetCategoryAsync(categoryId, ct) is null)
        {
            throw new InvalidOperationException($"分类不存在：{categoryId}");
        }
    }

    private Task WriteOperationLogAsync(
        int kind,
        int status,
        string scopeJson,
        long startedAtMs,
        string? detailJson,
        CancellationToken ct)
        => _history.InsertOperationAsync(
            new OperationLogRecord(
                Common.Ids.NewId(),
                kind,
                status,
                scopeJson,
                startedAtMs,
                _clock.UtcNowMs(),
                detailJson),
            ct);

    private static string EscapeJson(string value)
        => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
