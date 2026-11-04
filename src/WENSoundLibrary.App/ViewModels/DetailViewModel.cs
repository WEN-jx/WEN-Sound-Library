using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>标签 chip（可删除）。</summary>
public sealed class TagChip : ObservableObject
{
    public TagChip(string name)
    {
        Name = name;
    }

    public string Name { get; }
}

/// <summary>
/// 右侧详情 VM：AudioFileDetails 技术字段 + 用户元数据编辑（即时保存）+ 标签编辑 +
/// 四种身份（本地 ID / 平台资产 ID / 内容 ID / 物理路径）+ 待确认徽章 + 重命名历史。
/// </summary>
public sealed class DetailViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly CancellationTokenSource _cts = new();
    private string _newTagText = string.Empty;
    private string? _audioFileId;

    public DetailViewModel(AppHost host)
    {
        _host = host;
        ToggleFavoriteCommand = new RelayCommand(() => Favorite = !Favorite, () => _audioFileId is not null);
        AddTagCommand = new RelayCommand(AddTag);
        RemoveTagCommand = new RelayCommand<TagChip>(RemoveTag);
        SaveTextCommand = new RelayCommand(SaveTextFields);
        ToggleCollapseCommand = new RelayCommand(() => CollapseToggled?.Invoke(this, EventArgs.Empty));
    }

    public RelayCommand ToggleFavoriteCommand { get; }
    public RelayCommand AddTagCommand { get; }
    public RelayCommand<TagChip> RemoveTagCommand { get; }
    public RelayCommand SaveTextCommand { get; }

    /// <summary>请求收起/展开详情面板（§7：面板必须支持收起展开）。</summary>
    public RelayCommand ToggleCollapseCommand { get; }

    /// <summary>收起状态切换事件（MainViewModel 切换列宽）。</summary>
    public event EventHandler? CollapseToggled;

    public bool HasFile => _audioFileId is not null;

    /// <summary>详情 Tab 选中索引（0=信息 1=标签 2=历史；右键"查看详细信息"定位到 0）。</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    private int _selectedTabIndex;

    /// <summary>所属音频库名称（真实查询 libraries 表；未选中或库已移除时显示 --）。</summary>
    public string LibraryName { get; private set; } = "--";

    // ---- 技术信息 ----
    public string FileName { get; private set; } = string.Empty;
    public string Path { get; private set; } = string.Empty;
    public string SizeText { get; private set; } = string.Empty;
    public string DurationText { get; private set; } = string.Empty;
    public string Format { get; private set; } = string.Empty;
    public string SampleRateText { get; private set; } = string.Empty;
    public string ChannelsText { get; private set; } = string.Empty;
    public string BitDepthText { get; private set; } = string.Empty;
    public string BitrateText { get; private set; } = string.Empty;
    public string Codec { get; private set; } = string.Empty;
    public string HashState { get; private set; } = string.Empty;
    public string SyncState { get; private set; } = string.Empty;
    public string FileState { get; private set; } = string.Empty;
    public string ProbeError { get; private set; } = string.Empty;

    // ---- 身份 ----
    public string LocalId { get; private set; } = string.Empty;
    public string PlatformAssetIdText { get; private set; } = "未注册";
    public string ContentIdText { get; private set; } = "未计算";
    public string PhysicalPath { get; private set; } = string.Empty;
    public bool PendingVerification { get; private set; }

    // ---- 用户元数据 ----
    public string DisplayName { get; set; } = string.Empty;
    public string CategoryName { get; private set; } = "未分类";
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;

    private bool _favorite;

    public bool Favorite
    {
        get => _favorite;
        set
        {
            if (!SetProperty(ref _favorite, value) || _audioFileId is null)
            {
                return;
            }

            _ = SaveFieldAsync(() => _host.Metadata.SetFavoriteAsync(_audioFileId, value, _cts.Token), "收藏");
        }
    }

    /// <summary>用户元数据 - 分类下拉选项（null Id = 未分类）。</summary>
    public sealed record CategoryOption(string? Id, string Name);

    public ObservableCollectionX<TagChip> Tags { get; } = new();
    public ObservableCollectionX<string> RenameHistory { get; } = new();

    /// <summary>分类下拉选项（一次加载，会话内复用）。</summary>
    public ObservableCollectionX<CategoryOption> Categories { get; } = new();

    private CategoryOption? _selectedCategory;
    private bool _suppressCategorySave;

    /// <summary>
    /// 当前分类（UI 3.0：单文件也能直接改分类）。
    /// 此前只能通过"批量编辑"改分类，单个文件无法设置，用户要在两个窗口间折腾。
    /// </summary>
    public CategoryOption? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (!SetProperty(ref _selectedCategory, value))
            {
                return;
            }

            CategoryName = value?.Name ?? "未分类";
            OnPropertyChanged(nameof(CategoryName));

            if (_suppressCategorySave || _audioFileId is null || value is null)
            {
                return;
            }

            _ = SaveFieldAsync(async () =>
            {
                await _host.Metadata.SetCategoryAsync(_audioFileId, value.Id, _cts.Token);
                CategoryChanged?.Invoke(this, EventArgs.Empty);
            }, "分类");
        }
    }

    /// <summary>分类已写入（MainViewModel 可据此刷新列表中的"分类"列）。</summary>
    public event EventHandler? CategoryChanged;

    private async Task EnsureCategoriesAsync(CancellationToken ct)
    {
        if (Categories.Count > 0)
        {
            return;
        }

        try
        {
            var list = await _host.Metadata.ListCategoriesAsync(ct);
            Categories.Add(new CategoryOption(null, "未分类"));
            foreach (var category in list.OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.CurrentCulture))
            {
                Categories.Add(new CategoryOption(category.Id, category.Name));
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取分类列表失败");
        }
    }

    public string NewTagText
    {
        get => _newTagText;
        set => SetProperty(ref _newTagText, value);
    }

    public async Task LoadAsync(string audioFileId, CancellationToken ct = default)
    {
        _audioFileId = audioFileId;
        try
        {
            var details = await _host.Metadata.GetDetailsAsync(audioFileId, ct);
            if (details is null)
            {
                AppReports.Report($"详情不存在：{audioFileId}");
                return;
            }

            var file = details.File;
            FileName = file.FileName;
            Path = file.Path;
            PhysicalPath = file.Path;
            LibraryName = await ResolveLibraryNameAsync(file.LibraryId, ct);
            SizeText = Convert(d => new Converters.BytesToTextConverter().Convert(d, typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture) as string ?? string.Empty, file.FileSize);
            DurationText = Converters.MsToTimeTextConverter.Format(file.DurationMs ?? 0);
            Format = file.Extension.TrimStart('.').ToUpperInvariant();
            SampleRateText = file.SampleRate is > 0 ? $"{file.SampleRate} Hz" : "--";
            ChannelsText = file.Channels is > 0 ? file.Channels.Value.ToString() : "--";
            BitDepthText = file.BitDepth is > 0 ? $"{file.BitDepth} bit" : "--";
            BitrateText = file.Bitrate is > 0 ? $"{(file.Bitrate.Value / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} kbps" : "--";
            Codec = file.Codec ?? "--";
            HashState = file.HashStatus switch
            {
                HashStatus.Pending => "未计算",
                HashStatus.Computing => "计算中",
                HashStatus.Computed => "已计算",
                HashStatus.Failed => "失败",
                _ => "--",
            };
            SyncState = file.PlatformSyncState switch
            {
                PlatformSyncState.NotRegistered => "未注册",
                PlatformSyncState.Queued => "排队中",
                PlatformSyncState.Registered => "已注册",
                PlatformSyncState.Projected => "已投影",
                PlatformSyncState.Error => "错误",
                _ => "--",
            };
            FileState = AudioRowItem.StateBadgeOf(file.State);
            ProbeError = file.ProbeError ?? string.Empty;
            LocalId = file.Id;
            PlatformAssetIdText = string.IsNullOrEmpty(file.PlatformAssetId) ? "未注册" : file.PlatformAssetId;
            ContentIdText = string.IsNullOrEmpty(file.ContentHash) ? "未计算" : file.ContentHash;
            PendingVerification = _host.Events.PendingVerificationFileIds.Contains(file.Id);

            DisplayName = details.DisplayName ?? string.Empty;
            CategoryName = details.CategoryName ?? "未分类";
            Description = details.Description ?? string.Empty;
            Notes = details.Notes ?? string.Empty;
            _favorite = details.Favorite;

            await EnsureCategoriesAsync(ct);
            _suppressCategorySave = true;
            try
            {
                SelectedCategory =
                    Categories.FirstOrDefault(c => c.Id is not null && string.Equals(c.Id, details.CategoryId, StringComparison.Ordinal))
                    ?? Categories.FirstOrDefault(c => string.Equals(c.Name, CategoryName, StringComparison.CurrentCulture))
                    ?? Categories.FirstOrDefault();
            }
            finally
            {
                _suppressCategorySave = false;
            }

            Tags.Clear();
            foreach (var tag in details.Tags)
            {
                Tags.Add(new TagChip(tag.Name));
            }

            await LoadRenameHistoryAsync(audioFileId, ct);
            RaiseAll();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, $"加载详情失败：{FileName}");
        }
    }

    private static string Convert(Func<long, string> func, long value) => func(value);

    /// <summary>按 libraryId 查库名（真实数据；查不到显示 --）。</summary>
    private async Task<string> ResolveLibraryNameAsync(string libraryId, CancellationToken ct)
    {
        try
        {
            var libraries = await _host.LibraryService.ListLibrariesAsync(ct);
            return libraries.FirstOrDefault(l => l.Id == libraryId)?.Name ?? "--";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取所属音效库失败");
            return "--";
        }
    }

    private async Task LoadRenameHistoryAsync(string audioFileId, CancellationToken ct)
    {
        RenameHistory.Clear();
        var entries = await _host.HistoryRepo.ListRenamesByFileAsync(audioFileId, 50, ct);
        foreach (var entry in entries.OrderByDescending(e => e.CreatedAtMs))
        {
            var status = entry.Status switch
            {
                RenameStatus.Applied => "已应用",
                RenameStatus.Undone => "已回退",
                RenameStatus.Failed => "失败",
                _ => "未知",
            };
            var time = DateTimeOffset.FromUnixTimeMilliseconds(entry.CreatedAtMs).ToLocalTime();
            RenameHistory.Add($"{time:yyyy-MM-dd HH:mm}  {entry.OldFileName} → {entry.NewFileName}  [{status}]");
        }
    }

    public void AddTag()
    {
        var name = NewTagText.Trim();
        if (name.Length == 0 || _audioFileId is null)
        {
            return;
        }

        NewTagText = string.Empty;
        if (Tags.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Tags.Add(new TagChip(name));
        _ = SaveTagsAsync();
    }

    public void RemoveTag(TagChip? chip)
    {
        if (chip is null || _audioFileId is null)
        {
            return;
        }

        Tags.Remove(chip);
        _ = SaveTagsAsync();
    }

    public void SaveTextFields()
    {
        if (_audioFileId is null)
        {
            return;
        }

        _ = SaveFieldAsync(() => _host.Metadata.SetDisplayNameAsync(_audioFileId, EmptyToNull(DisplayName), _cts.Token), "显示名");
        _ = SaveFieldAsync(() => _host.Metadata.SetDescriptionAsync(_audioFileId, EmptyToNull(Description), _cts.Token), "描述");
        _ = SaveFieldAsync(() => _host.Metadata.SetNotesAsync(_audioFileId, EmptyToNull(Notes), _cts.Token), "备注");
    }

    private async Task SaveTagsAsync()
    {
        if (_audioFileId is null)
        {
            return;
        }

        try
        {
            var tags = Tags.Select(t => new TagInput(t.Name)).ToList();
            await _host.Metadata.SetTagsAsync(_audioFileId, tags, _cts.Token);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "标签保存失败");
        }
    }

    private async Task SaveFieldAsync(Func<Task> action, string field)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, $"{field}保存失败");
        }
    }

    private static string? EmptyToNull(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(HasFile));
        OnPropertyChanged(nameof(SelectedTabIndex));
        OnPropertyChanged(nameof(LibraryName));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(Format));
        OnPropertyChanged(nameof(SampleRateText));
        OnPropertyChanged(nameof(ChannelsText));
        OnPropertyChanged(nameof(BitDepthText));
        OnPropertyChanged(nameof(BitrateText));
        OnPropertyChanged(nameof(Codec));
        OnPropertyChanged(nameof(HashState));
        OnPropertyChanged(nameof(SyncState));
        OnPropertyChanged(nameof(FileState));
        OnPropertyChanged(nameof(ProbeError));
        OnPropertyChanged(nameof(LocalId));
        OnPropertyChanged(nameof(PlatformAssetIdText));
        OnPropertyChanged(nameof(ContentIdText));
        OnPropertyChanged(nameof(PhysicalPath));
        OnPropertyChanged(nameof(PendingVerification));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(CategoryName));
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(Favorite));
    }
}
