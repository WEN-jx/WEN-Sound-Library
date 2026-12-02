namespace WENSoundLibrary.Core.Ai;

using WENSoundLibrary.Core.Data;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Organize;
using WENSoundLibrary.Core.Rename;

/// <summary>AI 识别 + 应用结果。</summary>
public sealed record AiApplyResult(
    OrganizeApplyResult Organize,
    int Tagged,
    IReadOnlyList<string> Errors,
    string Summary)
{
    public string? BatchId => Organize.BatchId;
}

/// <summary>
/// AI 一键初筛/分类/重命名（V4）：
/// 1) 用 <see cref="IAudioClassifier"/>（YAMNet ONNX）识别每个文件的声音类型；
/// 2) AudioSet 标签经 <see cref="AudioSetUcsMapper"/> 映射到内置 UCS 风格分类；
/// 3) 用 <see cref="UcsNaming"/> 生成 UCS 统一命名预览（CAT_Category_Description_Variation）；
/// 4) 确认后复用 <see cref="LibraryOrganizer.ApplyAsync"/>（写分类 + RenameEngine 重命名，带冲突检查/历史/回退），
///    并把 Top 标签以 <see cref="MetaSource.Ai"/> 来源**只增不删**地写入 file_tags（不覆盖用户标签）。
/// </summary>
public sealed class AiOrganizeService
{
    private readonly IDatabase _db;
    private readonly IAudioClassifier _classifier;
    private readonly LibraryOrganizer _organizer;

    public AiOrganizeService(IDatabase database, IAudioClassifier classifier, LibraryOrganizer organizer)
    {
        _db = database ?? throw new ArgumentNullException(nameof(database));
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _organizer = organizer ?? throw new ArgumentNullException(nameof(organizer));
    }

    public IAudioClassifier Classifier => _classifier;

    /// <summary>
    /// 识别 + 生成命名预览（零副作用；不写库不改文件）。
    /// </summary>
    /// <param name="audioFileIds">只识别这些文件（“识别所选”）；为 null 时识别整库。</param>
    public async Task<LibraryAnalysis> AnalyzeAsync(
        string libraryId,
        AiClassifyOptions options,
        IProgress<AiProgress>? progress,
        CancellationToken ct = default,
        IReadOnlySet<string>? audioFileIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryId);
        ArgumentNullException.ThrowIfNull(options);

        var allFiles = await LoadFilesAsync(libraryId, ct);
        var files = audioFileIds is null || audioFileIds.Count == 0
            ? allFiles
            : allFiles.Where(f => audioFileIds.Contains(f.Id)).ToList();

        var libraryName = await GetLibraryNameAsync(libraryId, ct) ?? libraryId;
        var rows = new List<NamingFileRow>(files.Count);
        var usedVariations = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var classifierAvailable = _classifier.IsAvailable;
        var recognized = 0;
        var failed = 0;
        var preserved = 0;
        var done = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new AiProgress(++done, files.Count, file.FileName));

            var folderPath = Path.GetDirectoryName(file.Path) ?? string.Empty;
            var folderName = Path.GetFileName(folderPath);

            // V8 名称优先：文件名本身就是准确类别名（「雨声_屋檐」「Door Slam 01」）时，
            // 保留原名与原分类、不跑模型——模型只会把好名字改坏。只有 1234.wav 这类通用名才识别。
            if (options.PreserveNamedFiles && NameHeuristics.HasMeaningfulName(file.FileName, file.DisplayName))
            {
                var originalBase = Path.GetFileNameWithoutExtension(file.FileName);
                var keepCategory = string.IsNullOrWhiteSpace(file.CategoryName)
                    ? new UcsCategory("—", "—", "保留原分类", [])
                    : new UcsCategory(file.CategoryId ?? "—", file.CategoryName!, file.CategoryName!, []);
                rows.Add(new NamingFileRow(
                    file.Id,
                    file.Path,
                    file.FileName,
                    folderPath,
                    folderName,
                    file.DisplayName,
                    file.CategoryId,
                    file.CategoryName,
                    keepCategory,
                    originalBase,
                    0,
                    originalBase,
                    file.FileName,
                    false,
                    false,
                    null,
                    AiSource: AiSources.Preserved));
                preserved++;
                continue;
            }

            AiPrediction? top = null;
            string? error = null;
            if (classifierAvailable && !file.IsSystemFile())
            {
                try
                {
                    var predictions = await _classifier.ClassifyAsync(file.Path, options, ct);
                    top = predictions.Count > 0 ? predictions[0] : null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = ex.Message;
                }
            }
            else if (!classifierAvailable)
            {
                error = _classifier.UnavailableReason;
            }

            if (error is not null)
            {
                failed++;
            }
            else if (top is not null)
            {
                recognized++;
            }

            // 分类：AI Top 标签 → UCS 两级分类；识别失败/无命中按路径推断，最后 MIS。
            var soundClass = ResolveSoundClass(file, top);
            var category = ToUcsCategory(soundClass);
            var description = BuildDescriptionText(file, folderName, top, soundClass, options);
            var key = $"{folderPath}\u001f{category.CatId}\u001f{description.ToLowerInvariant()}";
            if (!usedVariations.TryGetValue(key, out var used))
            {
                used = [];
                usedVariations[key] = used;
            }

            var variation = 1;
            while (used.Contains(variation) && variation < 99)
            {
                variation++;
            }

            used.Add(variation);
            // V5：UCS 8.2.1 官方四段式 CatID_FXName_CreatorID_SourceID（变体序号写在 FXName 末）。
            var newBase = UcsNaming.BuildUcsFileName(
                category.CatId, description, options.CreatorId, libraryName, variation);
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

            string? conflict = error;
            if (conflict is null)
            {
                if (newFileName.Length > 240)
                {
                    conflict = "文件名过长";
                }
                else if (!sameAsCurrent && File.Exists(targetPath))
                {
                    conflict = "目标文件已存在";
                }
            }

            rows.Add(new NamingFileRow(
                file.Id,
                file.Path,
                file.FileName,
                folderPath,
                folderName,
                file.DisplayName,
                file.CategoryId,
                null,
                category,
                description,
                variation,
                newBase,
                newFileName,
                needsChange,
                conflict is null,
                conflict,
                top?.LabelEn,
                top?.LabelZh,
                top?.Score ?? 0,
                soundClass.FamilyZh,
                soundClass.CategoryZh,
                soundClass.SubZh,
                soundClass.CatId,
                error is not null ? AiSources.Inferred : AiSources.Recognized));
        }

        var summary = classifierAvailable
            ? $"AI 识别完成：识别 {recognized} 个，保留原名 {preserved} 个，失败/跳过 {failed} 个。"
            : $"AI 引擎不可用（{_classifier.UnavailableReason}），已按文件名/路径推断分类。";

        return new LibraryAnalysis(
            libraryId,
            await GetLibraryNameAsync(libraryId, ct) ?? libraryId,
            RootOf(files),
            libraryId,
            [],
            rows,
            0,
            0,
            files.Count(f => f.IsSystemFile()),
            summary);
    }

    /// <summary>
    /// 应用 AI 分析结果：写分类 + UCS 重命名（复用 LibraryOrganizer，带冲突检查/历史/回退），
    /// 然后把 Top 标签以 Ai 来源只增不删写入 file_tags。
    /// </summary>
    public async Task<AiApplyResult> ApplyAsync(
        LibraryAnalysis analysis,
        OrganizeApplyOptions options,
        IReadOnlySet<string> selectedAudioFileIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(selectedAudioFileIds);

        var organize = await _organizer.ApplyAsync(analysis, options, selectedAudioFileIds, ct);
        var errors = new List<string>(organize.Errors);
        var tagged = 0;

        if (options.ApplyCategories)
        {
            try
            {
                var rows = analysis.Files
                    .Where(r => selectedAudioFileIds.Contains(r.AudioFileId) && r.HasAi)
                    .ToList();
                tagged = await WriteAiTagsAsync(rows, ct);
            }
            catch (Exception ex)
            {
                errors.Add($"写入 AI 标签失败：{ex.Message}");
            }
        }

        var summaryParts = new List<string> { organize.Summary };
        if (options.ApplyCategories)
        {
            summaryParts.Add($"AI 标签 {tagged} 个");
        }

        return new AiApplyResult(organize, tagged, errors, string.Join("；", summaryParts));
    }

    /// <summary>只增不删：插入 AI 标签挂接（已存在同归一名的挂接或用户标签一律不动）。</summary>
    private async Task<int> WriteAiTagsAsync(IReadOnlyList<NamingFileRow> rows, CancellationToken ct)
    {
        var tagged = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            // 标签顺序即优先级：一级（环境声/音效）→ 二级（水流）→ AI 原始标签。
            var names = new List<string>(4);
            AddTag(names, row.AiFamilyZh);
            AddTag(names, row.AiSubZh);
            if (!string.IsNullOrWhiteSpace(row.AiLabelZh))
            {
                AddTag(names, row.AiLabelZh);
            }

            if (!string.IsNullOrWhiteSpace(row.AiLabelEn) &&
                !string.Equals(row.AiLabelEn, row.AiLabelZh, StringComparison.OrdinalIgnoreCase))
            {
                AddTag(names, row.AiLabelEn!.Split(',')[0].Trim());
            }

            if (names.Count == 0)
            {
                continue;
            }

            await using (var cmd = _db.Connection.CreateCommand())
            {
                // tags 表：id, name, normalized_name, created_at_ms —— 归一名唯一，已存在则不动。
                var tagValues = string.Join(',', names.Select((_, i) =>
                    $"($id{i}, $name{i}, $norm{i}, $cat)"));
                for (var i = 0; i < names.Count; i++)
                {
                    cmd.Parameters.AddWithValue($"$id{i}", Common.Ids.NewId());
                    cmd.Parameters.AddWithValue($"$name{i}", names[i]);
                    cmd.Parameters.AddWithValue($"$norm{i}", names[i].ToLowerInvariant());
                }

                cmd.Parameters.AddWithValue("$cat", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                cmd.CommandText =
                    "INSERT INTO tags (id, name, normalized_name, created_at_ms) VALUES " + tagValues +
                    " ON CONFLICT(normalized_name) DO NOTHING";
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await using (var cmd = _db.Connection.CreateCommand())
            {
                var selectTagIds = string.Join(" UNION ALL ", names.Select((_, i) =>
                    $"SELECT $norm{i} AS norm"));
                cmd.CommandText =
                    "INSERT INTO file_tags (audio_file_id, tag_id, source, created_at_ms) " +
                    $"SELECT $fid, t.id, {(int)MetaSource.Ai}, $cat " +
                    $"FROM tags t WHERE t.normalized_name IN ({selectTagIds}) " +
                    "ON CONFLICT(audio_file_id, tag_id) DO NOTHING";
                cmd.Parameters.AddWithValue("$fid", row.AudioFileId);
                for (var i = 0; i < names.Count; i++)
                {
                    cmd.Parameters.AddWithValue($"$norm{i}", names[i].ToLowerInvariant());
                }

                cmd.Parameters.AddWithValue("$cat", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                tagged += await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        return tagged;
    }

    /// <summary>把标签去重后加入列表（忽略大小写与首尾空白）。</summary>
    private static void AddTag(List<string> names, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var tag = value.Trim();
        if (tag.Length == 0)
        {
            return;
        }

        if (!names.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(tag);
        }
    }

    /// <summary>
    /// 解析单个文件的两级分类：
    /// 识别成功 → 先用 AI 标签走 UCS 官方大类/子类；识别失败 → 用路径/文件名推断内置分类再落到 UCS 大类。
    /// </summary>
    private static AiSoundClass ResolveSoundClass(AiFileContext file, AiPrediction? top)
    {
        if (top is not null)
        {
            return top.SoundClass
                   ?? UcsResolver.Resolve(top.LabelEn, top.LabelZh, top.UcsCatId);
        }

        var fallback = InferCategoryFromPath(file);
        return UcsResolver.Resolve(null, null, fallback.CatId);
    }

    /// <summary>把两级分类变成 LibraryOrganizer 需要的 UcsCategory（CatId 落库为分类 id）。</summary>
    private static UcsCategory ToUcsCategory(AiSoundClass soundClass)
    {
        var official = UcsOfficialCatalog.ByCatId(soundClass.CatId);
        if (official is not null)
        {
            return new UcsCategory(
                official.CatId,
                official.SubEn,
                official.SubZh,
                [official.SubEn, official.SubZh, official.CategoryEn, official.CategoryZh]);
        }

        return UcsCatalog.ByCatId(soundClass.CatId)
               ?? UcsCatalog.ByCatId("MIS")
               ?? new UcsCategory("MIS", "Miscellaneous", "其他", []);
    }

    /// <summary>UCS 的 FXName 段：优先 AI 中文标签，其次原文件名描述。</summary>
    private static string BuildDescriptionText(
        AiFileContext file,
        string folderName,
        AiPrediction? top,
        AiSoundClass soundClass,
        AiClassifyOptions options)
    {
        if (options.UseAiLabelAsDescription && top is not null && !string.IsNullOrWhiteSpace(top.LabelZh))
        {
            return top.LabelZh.Trim();
        }

        var original = string.IsNullOrWhiteSpace(file.DisplayName) ? file.FileName : file.DisplayName!;
        var description = UcsNaming.BuildDescription(original, folderName, out _);
        if (!string.IsNullOrWhiteSpace(description) &&
            !string.Equals(description, "Sound", StringComparison.Ordinal))
        {
            return description;
        }

        // 文件名没有可用信息时，退到二级分类名，保证 FXName 段不为空。
        return string.IsNullOrWhiteSpace(soundClass.SubZh) ? "Sound" : soundClass.SubZh;
    }

    private static UcsCategory InferCategoryFromPath(AiFileContext file)
        => UcsCatalog.InferFromPath(file.Path)
           ?? UcsCatalog.InferFromText(file.FileName)
           ?? UcsCatalog.ByCatId("MIS")!;

    private async Task<IReadOnlyList<AiFileContext>> LoadFilesAsync(string libraryId, CancellationToken ct)
    {
        var result = new List<AiFileContext>();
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
            result.Add(new AiFileContext(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetString(6) : null));
        }

        return result;
    }

    private async Task<string?> GetLibraryNameAsync(string libraryId, CancellationToken ct)
    {
        await using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM libraries WHERE id = $l";
        cmd.Parameters.AddWithValue("$l", libraryId);
        var scalar = await cmd.ExecuteScalarAsync(ct);
        return scalar as string;
    }

    private static string RootOf(IReadOnlyList<AiFileContext> files)
        => files.Count == 0 ? string.Empty : Path.GetDirectoryName(files[0].Path) ?? string.Empty;

    private sealed record AiFileContext(
        string Id,
        string Path,
        string FileName,
        string? Extension,
        string? DisplayName,
        string? CategoryId,
        string? CategoryName)
    {
        public bool IsSystemFile()
        {
            var name = FileName;
            return name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals(".ds_store", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("~$", StringComparison.Ordinal);
        }
    }
}
