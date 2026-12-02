using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Rename;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Core.Tags;

namespace WENSoundLibrary.Core.Organize;

/// <summary>一个真实文件夹（只读投影）。</summary>
public sealed record FolderCandidate(string Path, string Name, int Depth, int FileCount);

/// <summary>
/// 相似文件夹分组。只用于展示建议和生成分类，不会移动/重命名磁盘文件夹。
/// </summary>
public sealed record FolderGroup(
    string Key,
    string SuggestedName,
    UcsCategory Category,
    IReadOnlyList<FolderCandidate> Folders,
    bool IsSimilar,
    string Reason)
{
    public int FileCount => Folders.Sum(f => f.FileCount);
    public int FolderCount => Folders.Count;
    public string FolderPaths => string.Join(Environment.NewLine, Folders.Select(f => f.Path));
    public string CategoryLabel => Category.Label;
}

/// <summary>预览行来源常量（避免各处拼字符串漂移）。</summary>
public static class AiSources
{
    /// <summary>文件名已有明确语义，保留原名与原分类（V8 名称优先）。</summary>
    public const string Preserved = "保留原名";

    /// <summary>YAMNet 识别成功。</summary>
    public const string Recognized = "AI 识别";

    /// <summary>识别不可用/失败，按路径与文件名推断。</summary>
    public const string Inferred = "路径推断";
}

/// <summary>单个音频文件的 UCS 命名预览行。</summary>
public sealed record NamingFileRow(
    string AudioFileId,
    string Path,
    string FileName,
    string FolderPath,
    string FolderName,
    string? DisplayName,
    string? ExistingCategoryId,
    string? ExistingCategoryName,
    UcsCategory Category,
    string Description,
    int Variation,
    string NewBaseName,
    string NewFileName,
    bool NeedsChange,
    bool IsSelected,
    string? ConflictReason,
    // AI 识别扩展字段（V4）：普通整理流程为 null。
    string? AiLabelEn = null,
    string? AiLabelZh = null,
    float AiScore = 0,
    // AI 两级分类扩展字段（V5）：一级声音家族 / 二级 UCS 大类、子类 / 官方 CatID。
    string? AiFamilyZh = null,
    string? AiCategoryZh = null,
    string? AiSubZh = null,
    string? AiCatId = null,
    // V8：这条结果是怎么来的（保留原名 / AI 识别 / 路径推断），用于预览表与摘要。
    string? AiSource = null)
{
    public string OldName => string.IsNullOrWhiteSpace(DisplayName) ? FileName : DisplayName;
    public string CategoryLabel => Category.Label;
    public string FolderLabel => string.IsNullOrWhiteSpace(FolderName) ? FolderPath : FolderName;
    public bool CanSelect => NeedsChange && string.IsNullOrEmpty(ConflictReason);
    public bool HasAi => !string.IsNullOrWhiteSpace(AiLabelEn);

    /// <summary>来源标签（保留原名 / AI 识别 / 路径推断）。</summary>
    public string SourceLabel => string.IsNullOrWhiteSpace(AiSource) ? "—" : AiSource!;

    /// <summary>该行是否被「名称优先」策略保留（不识别、不改名、不写分类）。</summary>
    public bool IsPreserved => string.Equals(AiSource, AiSources.Preserved, StringComparison.Ordinal);

    /// <summary>原分类展示（未分类 / 分类名）；与 AI 建议分类分列显示，互不覆盖。</summary>
    public string ExistingCategoryLabel => string.IsNullOrWhiteSpace(ExistingCategoryName) ? "未分类" : ExistingCategoryName!;

    /// <summary>一级分类展示（环境声/音效/人声/动物/音乐/机械与交通）；无 AI 结果时为 “—”。</summary>
    public string AiFamilyLabel => string.IsNullOrWhiteSpace(AiFamilyZh) ? "—" : AiFamilyZh!;

    /// <summary>二级分类展示（水 · 水流）；无 AI 结果时为 “—”。</summary>
    public string AiPathLabelText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AiSubZh))
            {
                return "—";
            }

            return string.IsNullOrWhiteSpace(AiCategoryZh) ||
                   string.Equals(AiCategoryZh, AiSubZh, StringComparison.Ordinal)
                ? AiSubZh!
                : $"{AiCategoryZh} · {AiSubZh}";
        }
    }
}

/// <summary>一次库整理分析结果（零副作用）。</summary>
public sealed record LibraryAnalysis(
    string LibraryId,
    string LibraryName,
    string RootPath,
    string SuggestedLibraryName,
    IReadOnlyList<FolderGroup> FolderGroups,
    IReadOnlyList<NamingFileRow> Files,
    int SimilarFolderGroups,
    int SimilarFolderCount,
    int SkippedSystemFiles,
    string Summary);

/// <summary>应用选项。命名默认“仅显示名”，物理重命名必须由用户显式勾选。</summary>
public sealed record OrganizeApplyOptions(
    bool ApplyNaming,
    bool ChangePhysicalFile,
    bool ApplyCategories,
    bool ApplyLibraryName,
    string? NewLibraryName);

public sealed record OrganizeApplyResult(
    string? BatchId,
    int CategoriesUsed,
    int Categorized,
    int Renamed,
    int RenameFailed,
    int RenameConflicts,
    bool LibraryRenamed,
    IReadOnlyList<string> Errors,
    string Summary);

/// <summary>
/// 音效库整理：扫描 folders/audio_files 投影，按文件夹名聚类相似文件夹，
/// 推断 UCS 风格分类，生成逐文件命名预览，并在用户确认后写分类/显示名/可选物理文件名。
///
/// 安全边界：
/// - 不重命名或移动文件夹；不移动音频到其他目录；
/// - 预览零副作用；
/// - 复用 RenameEngine 的冲突检查、操作历史与回退；
/// - 系统文件（Thumbs.db/desktop.ini 等）不参与命名。
/// </summary>
public sealed class LibraryOrganizer
{
    private static readonly HashSet<string> SystemFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db", "desktop.ini", ".ds_store",
    };

    private readonly IDatabase _db;
    private readonly LibraryRepository _libraries;
    private readonly IMetadataService _metadata;
    private readonly LibraryService _libraryService;
    private readonly IRenameEngine _rename;

    public LibraryOrganizer(
        IDatabase database,
        IMetadataService metadata,
        LibraryService libraryService,
        IRenameEngine rename)
    {
        _db = database ?? throw new ArgumentNullException(nameof(database));
        _libraries = new LibraryRepository(database);
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        _libraryService = libraryService ?? throw new ArgumentNullException(nameof(libraryService));
        _rename = rename ?? throw new ArgumentNullException(nameof(rename));
    }

    public async Task<LibraryAnalysis> AnalyzeAsync(string libraryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        var library = await _libraries.GetByIdAsync(libraryId, ct)
            ?? throw new InvalidOperationException($"音效库不存在：{libraryId}");

        var candidates = await LoadFoldersAsync(libraryId, ct);
        var groups = BuildGroups(candidates, library);
        var groupByFolder = groups
            .SelectMany(g => g.Folders.Select(f => (f.Path, Group: g)))
            .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First().Group, StringComparer.OrdinalIgnoreCase);

        var files = await LoadFilesAsync(libraryId, ct);
        var rows = new List<NamingFileRow>(files.Count);
        var usedVariations = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var skipped = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (IsSystemFile(file.FileName))
            {
                skipped++;
                continue;
            }

            var folderPath = Path.GetDirectoryName(file.Path) ?? library.RootPath;
            var folderName = Path.GetFileName(folderPath);
            if (!groupByFolder.TryGetValue(folderPath, out var group))
            {
                // 扫描投影缺失时仍然可以命名：按路径推断分类。
                var category = UcsCatalog.InferFromPath(folderPath) ?? UcsCatalog.ByCatId("MIS")!;
                group = new FolderGroup(folderPath, folderName, category,
                    [new FolderCandidate(folderPath, folderName, 0, 0)], false, "未在 folders 投影中找到");
            }

            var existingCategory = UcsCatalog.ByName(file.CategoryName);
            var categoryForFile = existingCategory ?? group.Category;
            var originalName = string.IsNullOrWhiteSpace(file.DisplayName) ? file.FileName : file.DisplayName!;

            var description = UcsNaming.BuildDescription(originalName, folderName, out var suffixVariation);
            var key = $"{folderPath}\u001f{categoryForFile.CatId}\u001f{description.ToLowerInvariant()}";
            if (!usedVariations.TryGetValue(key, out var used))
            {
                used = [];
                usedVariations[key] = used;
            }

            var variation = Math.Clamp(suffixVariation ?? 1, 1, 99);
            while (used.Contains(variation) && variation < 99)
            {
                variation++;
            }

            used.Add(variation);
            var subcategory = UcsNaming.BuildSubcategory(categoryForFile, folderName);
            var newBase = UcsNaming.BuildFileName(categoryForFile, description, variation, subcategory);
            var extension = string.IsNullOrWhiteSpace(file.Extension) ? ".wav" : file.Extension;
            var newFileName = newBase + extension;
            var targetPath = Path.Combine(folderPath, newFileName);
            var sameAsCurrent = string.Equals(targetPath, file.Path, StringComparison.OrdinalIgnoreCase);
            var needsChange = !string.Equals(newBase, Path.GetFileNameWithoutExtension(file.FileName),
                StringComparison.OrdinalIgnoreCase);
            if (!needsChange && !string.IsNullOrWhiteSpace(file.DisplayName))
            {
                needsChange = !string.Equals(newBase, file.DisplayName, StringComparison.OrdinalIgnoreCase);
            }

            string? conflict = null;
            if (newFileName.Length > 240)
            {
                conflict = "文件名过长";
            }
            else if (!sameAsCurrent && File.Exists(targetPath))
            {
                conflict = "目标文件已存在";
            }

            // 默认选中所有无冲突文件：即使文件名已无需变化，也允许把推断分类写入。
            // 真正执行命名时只处理 CanSelect（NeedsChange 且无冲突）的行。
            var selected = conflict is null;
            rows.Add(new NamingFileRow(
                file.Id,
                file.Path,
                file.FileName,
                folderPath,
                folderName,
                file.DisplayName,
                file.CategoryId,
                file.CategoryName,
                categoryForFile,
                description,
                variation,
                newBase,
                newFileName,
                needsChange,
                selected,
                conflict));
        }

        var similarGroups = groups.Where(g => g.IsSimilar).ToList();
        var similarFolderCount = similarGroups.Sum(g => g.FolderCount);
        var totalFolderCount = groups.Sum(g => g.FolderCount);
        var renameable = rows.Count(r => r.CanSelect);
        var summary =
            $"文件夹 {totalFolderCount} 个；检测到 {similarGroups.Count} 组相似/同名文件夹" +
            $"（{similarFolderCount} 个目录）；可命名 {renameable} 个" +
            (skipped > 0 ? $"，跳过系统文件 {skipped} 个" : string.Empty) + "。";

        return new LibraryAnalysis(
            library.Id,
            library.Name,
            library.RootPath,
            SuggestLibraryName(library.Name, library.RootPath),
            groups,
            rows,
            similarGroups.Count,
            similarFolderCount,
            skipped,
            summary);
    }

    /// <summary>
    /// 应用分析结果。只处理 <paramref name="selectedAudioFileIds"/> 中的文件（null=使用预览默认选中项）。
    /// </summary>
    public async Task<OrganizeApplyResult> ApplyAsync(
        LibraryAnalysis analysis,
        OrganizeApplyOptions options,
        IReadOnlySet<string>? selectedAudioFileIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(options);

        var selected = analysis.Files
            .Where(r => selectedAudioFileIds is null ? r.IsSelected : selectedAudioFileIds.Contains(r.AudioFileId))
            .ToList();
        var errors = new List<string>();
        var categoriesUsed = 0;
        var categorized = 0;
        var renamed = 0;
        var renameFailed = 0;
        var renameConflicts = 0;
        var libraryRenamed = false;
        string? batchId = null;

        if (options.ApplyCategories && selected.Count > 0)
        {
            try
            {
                var categoryIds = await EnsureCategoriesAsync(selected, ct);
                categoriesUsed = categoryIds.Count;
                var edits = selected
                    .Where(r => categoryIds.ContainsKey(r.Category.CatId))
                    .Select(r => new AudioFileFieldEdit(
                        r.AudioFileId,
                        CategoryId: categoryIds[r.Category.CatId]))
                    .ToList();
                if (edits.Count > 0)
                {
                    var result = await _metadata.BatchEditAtomicAsync(edits, ct);
                    categorized = result.Succeeded;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"写入分类失败：{ex.Message}");
            }
        }

        if (options.ApplyNaming)
        {
            try
            {
                var targets = selected
                    .Where(r => r.CanSelect)
                    .Select(r => new RenameTarget(r.AudioFileId, r.NewBaseName))
                    .ToList();
                if (targets.Count > 0)
                {
                    var preview = _rename.PreviewNamed(targets, options.ChangePhysicalFile);
                    renameConflicts = preview.Items.Count(i => i.HasConflict);
                    batchId = Guid.NewGuid().ToString("N");
                    var plan = new RenamePlan(
                        batchId,
                        analysis.LibraryId,
                        options.ChangePhysicalFile,
                        "UCS",
                        preview.Items,
                        "user");
                    var outcome = await _rename.ExecuteAsync(plan, ct);
                    renamed = outcome.Succeeded;
                    renameFailed = outcome.Failed;
                    errors.AddRange(outcome.Failures.Take(5).Select(f => $"命名失败：{f.NewFileName}：{f.Error}"));
                }
            }
            catch (Exception ex)
            {
                errors.Add($"写入命名失败：{ex.Message}");
            }
        }

        if (options.ApplyLibraryName && !string.IsNullOrWhiteSpace(options.NewLibraryName))
        {
            try
            {
                var result = await _libraryService.RenameLibraryAsync(analysis.LibraryId, options.NewLibraryName!, ct);
                if (result.IsSuccess)
                {
                    libraryRenamed = true;
                }
                else
                {
                    errors.Add($"音效库重命名失败：{result.Error?.Message ?? result.Error?.Code}");
                }
            }
            catch (Exception ex)
            {
                errors.Add($"音效库重命名失败：{ex.Message}");
            }
        }

        var summaryParts = new List<string>();
        if (options.ApplyCategories)
        {
            summaryParts.Add($"分类 {categorized} 个");
        }

        if (options.ApplyNaming)
        {
            summaryParts.Add($"命名成功 {renamed} 个");
            if (renameFailed > 0)
            {
                summaryParts.Add($"失败 {renameFailed} 个");
            }

            if (renameConflicts > 0)
            {
                summaryParts.Add($"冲突 {renameConflicts} 个");
            }
        }

        if (options.ApplyLibraryName)
        {
            summaryParts.Add(libraryRenamed ? "库名已更新" : "库名未更新");
        }

        return new OrganizeApplyResult(
            batchId,
            categoriesUsed,
            categorized,
            renamed,
            renameFailed,
            renameConflicts,
            libraryRenamed,
            errors,
            summaryParts.Count == 0 ? "没有执行任何操作。" : string.Join("；", summaryParts) + "。");
    }

    private async Task<Dictionary<string, string>> EnsureCategoriesAsync(
        IReadOnlyList<NamingFileRow> rows, CancellationToken ct)
    {
        var existing = await _metadata.ListCategoriesAsync(ct);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in rows.Select(r => r.Category).DistinctBy(c => c.CatId, StringComparer.OrdinalIgnoreCase))
        {
            var match = existing.FirstOrDefault(c =>
                string.Equals(c.UcsCatId, category.CatId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Name, category.Name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                var id = await _metadata.CreateCategoryAsync(category.Name, category.CatId, null, ct);
                match = new CategoryRecord(id, category.Name, category.CatId, null, true, existing.Count, 0);
                existing = existing.Append(match).ToList();
            }

            map[category.CatId] = match.Id;
        }

        return map;
    }

    private async Task<IReadOnlyList<FolderCandidate>> LoadFoldersAsync(string libraryId, CancellationToken ct)
    {
        var result = new List<FolderCandidate>();
        await using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT path, name, depth, file_count FROM folders " +
            "WHERE library_id = $l AND file_count > 0 ORDER BY depth, path";
        cmd.Parameters.AddWithValue("$l", libraryId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new FolderCandidate(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetInt32(3)));
        }

        return result;
    }

    private async Task<IReadOnlyList<FileContext>> LoadFilesAsync(string libraryId, CancellationToken ct)
    {
        var result = new List<FileContext>();
        await using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText =
            "SELECT f.id, f.path, f.file_name, f.extension, m.display_name, m.category_id, c.name " +
            "FROM audio_files f " +
            "LEFT JOIN file_user_meta m ON m.audio_file_id = f.id " +
            "LEFT JOIN categories c ON c.id = m.category_id " +
            "WHERE f.library_id = $l ORDER BY f.path";
        cmd.Parameters.AddWithValue("$l", libraryId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new FileContext(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return result;
    }

    private static List<FolderGroup> BuildGroups(IReadOnlyList<FolderCandidate> candidates, SoundLibrary library)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var parent = Enumerable.Range(0, candidates.Count).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        var normalized = candidates.Select(c => FolderNameNormalizer.NormalizeForComparison(c.Name)).ToArray();
        for (var i = 0; i < candidates.Count; i++)
        {
            for (var j = i + 1; j < candidates.Count; j++)
            {
                if (normalized[i].Length > 0 && string.Equals(normalized[i], normalized[j], StringComparison.Ordinal))
                {
                    Union(i, j);
                    continue;
                }

                if (FolderNameNormalizer.Similarity(candidates[i].Name, candidates[j].Name) >= 0.86)
                {
                    Union(i, j);
                }
            }
        }

        var groups = new List<FolderGroup>();
        foreach (var cluster in candidates.Select((c, i) => (Candidate: c, Root: Find(i))).GroupBy(x => x.Root))
        {
            var folders = cluster.Select(x => x.Candidate).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var first = folders[0];
            var display = first.Depth == 0 && !string.IsNullOrWhiteSpace(library.Name)
                ? library.Name
                : FolderNameNormalizer.ToDisplayName(first.Name);
            if (string.IsNullOrWhiteSpace(display))
            {
                display = first.Name;
            }

            var category = UcsCatalog.InferFromText(string.Join(' ', folders.Select(f => f.Name)))
                           ?? UcsCatalog.InferFromPath(first.Path)
                           ?? UcsCatalog.ByCatId("MIS")!;
            var isExact = folders.Select(f => FolderNameNormalizer.NormalizeForComparison(f.Name))
                .Distinct(StringComparer.Ordinal).Count() == 1;
            var reason = folders.Count > 1
                ? (isExact
                    ? $"同名文件夹：分布在 {folders.Count} 个位置"
                    : $"名称相似：折叠到同一组（最高相似度 {folders.SelectMany((a, i) => folders.Skip(i + 1).Select(b => FolderNameNormalizer.Similarity(a.Name, b.Name))).DefaultIfEmpty(0).Max():P0}）")
                : "独立文件夹";
            groups.Add(new FolderGroup(
                string.Join('|', folders.Select(f => f.Path)),
                display,
                category,
                folders,
                folders.Count > 1,
                reason));
        }

        return groups
            .OrderByDescending(g => g.IsSimilar)
            .ThenByDescending(g => g.FileCount)
            .ThenBy(g => g.SuggestedName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsSystemFile(string fileName)
    {
        if (SystemFileNames.Contains(fileName) || fileName.StartsWith("~$", StringComparison.Ordinal))
        {
            return true;
        }

        return fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    private static string SuggestLibraryName(string libraryName, string rootPath)
    {
        var raw = string.IsNullOrWhiteSpace(libraryName)
            ? Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : libraryName.Trim();
        var asciiWords = Regex.Matches(raw, @"[A-Za-z][A-Za-z0-9&'\.\-]*|\d{1,3}")
            .Select(m => m.Value.Trim())
            .Where(w => w.Length > 0)
            .ToList();
        var candidate = asciiWords.Count >= 2 ? string.Join(' ', asciiWords) : raw;
        // 去掉开头的碟号/序号，但保留结尾的 Volume 2。
        candidate = Regex.Replace(candidate, @"^\s*\d{1,3}\s*[-_.、]?\s*", string.Empty);
        candidate = Regex.Replace(candidate, @"\s+", " ").Trim();
        return candidate.Length == 0 ? raw : candidate;
    }

    private sealed record FileContext(
        string Id,
        string Path,
        string FileName,
        string Extension,
        string? DisplayName,
        string? CategoryId,
        string? CategoryName);
}
