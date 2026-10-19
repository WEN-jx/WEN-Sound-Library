using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>列表行 VM（AudioListItem 的展示投影）。</summary>
public sealed class AudioRowItem : ObservableObject
{
    public AudioRowItem(AudioListItem item)
    {
        Item = item;
        Id = item.Id;
        DisplayName = string.IsNullOrWhiteSpace(item.DisplayName) ? item.FileName : item.DisplayName;
        FileName = item.FileName;
        Path = item.Path;
        DurationText = Converters.MsToTimeTextConverter.Format(item.DurationMs ?? 0);
        SizeText = new Converters.BytesToTextConverter().Convert(item.FileSize, typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture) as string ?? string.Empty;
        Format = item.Extension.TrimStart('.').ToUpperInvariant();
        SampleRateText = item.SampleRate is > 0 ? $"{item.SampleRate} Hz" : "--";
        ChannelsText = item.Channels is > 0 ? item.Channels.Value.ToString() : "--";
        Favorite = item.Favorite;
        StateBadge = StateBadgeOf(item.State);
        _categoryText = string.IsNullOrWhiteSpace(item.CategoryName) ? "未分类" : item.CategoryName;
        TagsText = item.Tags.Count > 0 ? string.Join(", ", item.Tags) : string.Empty;
    }

    public AudioListItem Item { get; }

    public string Id { get; }
    public string DisplayName { get; }
    public string FileName { get; }
    public string Path { get; }
    public string DurationText { get; }
    public string SizeText { get; }
    public string Format { get; }
    public string SampleRateText { get; }
    public string ChannelsText { get; }
    public string TagsText { get; }
    public string StateBadge { get; }

    private string _categoryText = "未分类";

    /// <summary>分类列文本（在详情面板改分类后就地刷新，不必整表重查）。</summary>
    public string CategoryText
    {
        get => _categoryText;
        set => SetProperty(ref _categoryText, value);
    }

    /// <summary>显示名与原文件名不同时才展示原文件名。</summary>
    public bool ShowFileName => !string.Equals(DisplayName, FileName, StringComparison.OrdinalIgnoreCase);

    private bool _favorite;

    public bool Favorite
    {
        get => _favorite;
        set => SetProperty(ref _favorite, value);
    }

    private bool _selected;

    public bool IsRowSelected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    public static string StateBadgeOf(AudioFileState state) => state switch
    {
        AudioFileState.Missing => "缺失",
        AudioFileState.OfflineVolume => "离线卷",
        AudioFileState.Conflict => "冲突",
        _ => string.Empty,
    };
}

/// <summary>
/// 文件列表 VM：虚拟列表 + keyset 续页 + 选择。不做全表加载；
/// 首页查询与续页都由 <see cref="IAudioSearchService"/> 完成，取消令牌全程传递。
/// </summary>
public sealed class FileListViewModel : ObservableObject
{
    private readonly AppHost _host;
    private CancellationTokenSource _queryCts = new();
    private string? _nextCursor;
    private bool _loading;
    private long _totalCount;
    private string _selectionSummary = string.Empty;

    public FileListViewModel(AppHost host, UiSettings ui)
    {
        _host = host;
        Ui = ui;
        Ui.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(UiSettings.RowHeightPx) or nameof(UiSettings.DensityIndex))
            {
                OnPropertyChanged(nameof(RowHeightPx));
            }
        };
        AuditionCommand = new RelayCommand<AudioRowItem>(Audition);
        ToggleFavoriteCommand = new RelayCommand<AudioRowItem>(row => _ = ToggleFavoriteAsync(row));
        CopyPathCommand = new RelayCommand<AudioRowItem>(CopyPath);
        OpenInExplorerCommand = new RelayCommand<AudioRowItem>(OpenInExplorer);
        ShowDetailCommand = new RelayCommand<AudioRowItem>(ShowDetail);
        LoadMoreCommand = new RelayCommand(LoadMoreAsync, () => _nextCursor is not null && !_loading);
    }

    public ObservableCollectionX<AudioRowItem> Items { get; } = new();
    public ObservableCollectionX<AudioRowItem> SelectedItems { get; } = new();

    /// <summary>界面偏好（行高等），转发给列表样式绑定。</summary>
    public UiSettings Ui { get; }

    /// <summary>素材行行高（像素），绑定 ListViewItem.Height。</summary>
    public double RowHeightPx => Ui.RowHeightPx;

    /// <summary>状态栏用选择摘要：未选择时为空。</summary>
    public string SelectionSummary
    {
        get => _selectionSummary;
        private set => SetProperty(ref _selectionSummary, value);
    }

    public event EventHandler<AudioRowItem>? ItemActivated;
    public event EventHandler<AudioRowItem>? SelectionChanged;

    private AudioSearchQuery _criteria = new();

    public AudioRowItem? SelectedItem { get; set; }

    public bool Loading
    {
        get => _loading;
        private set => SetProperty(ref _loading, value);
    }

    public long TotalCount
    {
        get => _totalCount;
        private set => SetProperty(ref _totalCount, value);
    }

    public RelayCommand<AudioRowItem> AuditionCommand { get; }
    public RelayCommand<AudioRowItem> ToggleFavoriteCommand { get; }
    public RelayCommand<AudioRowItem> CopyPathCommand { get; }
    public RelayCommand<AudioRowItem> OpenInExplorerCommand { get; }
    public RelayCommand<AudioRowItem> ShowDetailCommand { get; }
    public RelayCommand LoadMoreCommand { get; }

    // ---- 空状态（§11：无库 / 无结果 / 加载中必须有明确引导，不留空白列表）----
    private bool _emptyNoLibrary;
    private bool _emptyNoResult;
    private bool _emptyLoading;

    /// <summary>一个音频库都未添加（引导添加库）。</summary>
    public bool EmptyNoLibrary
    {
        get => _emptyNoLibrary;
        private set => SetProperty(ref _emptyNoLibrary, value);
    }

    /// <summary>条件有结果但当前查询为空（无结果引导）。</summary>
    public bool EmptyNoResult
    {
        get => _emptyNoResult;
        private set => SetProperty(ref _emptyNoResult, value);
    }

    /// <summary>查询进行中（加载中引导）。</summary>
    public bool EmptyLoading
    {
        get => _emptyLoading;
        private set => SetProperty(ref _emptyLoading, value);
    }

    /// <summary>查询结束时由 MainViewModel 调用：判定空状态类型。</summary>
    public void SetEmptyState(bool hasLibraries, bool queryActive)
    {
        if (Items.Count > 0 || Loading)
        {
            EmptyNoLibrary = false;
            EmptyNoResult = false;
            EmptyLoading = false;
            return;
        }

        if (!hasLibraries && !queryActive)
        {
            EmptyNoLibrary = true;
            EmptyNoResult = false;
            EmptyLoading = false;
        }
        else
        {
            EmptyNoLibrary = false;
            EmptyNoResult = true;
            EmptyLoading = false;
        }
    }

    /// <summary>请求查看详情（右键"查看详细信息"）：切到详情信息 Tab。</summary>
    public event EventHandler<AudioRowItem>? ShowDetailRequested;

    /// <summary>首页加载（条件变化时调用，旧请求一律取消）。</summary>
    public async Task LoadAsync(AudioSearchQuery query, CancellationToken ct = default)
    {
        await _queryCts.CancelAsync();
        _queryCts.Dispose();
        _queryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _queryCts.Token;

        Loading = true;
        Items.Clear();
        SelectedItems.Clear();
        SelectedItem = null;
        SelectionSummary = string.Empty;
        _nextCursor = null;
        _criteria = query;
        EmptyLoading = true;
        EmptyNoLibrary = false;
        EmptyNoResult = false;

        try
        {
            var page = await _host.Search.SearchAsync(query, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            foreach (var item in page.Items)
            {
                Items.Add(new AudioRowItem(item));
            }

            _nextCursor = page.NextCursor;
            TotalCount = page.ApproxTotal;
        }
        catch (OperationCanceledException)
        {
            // 取消：结果作废
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "列表加载失败");
        }
        finally
        {
            Loading = false;
            EmptyLoading = false;
            LoadMoreCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>keyset 续页（滚动到底调用）。</summary>
    public async Task LoadMoreAsync()
    {
        if (_nextCursor is null || _loading)
        {
            return;
        }

        Loading = true;
        try
        {
            var page = await _host.Search.SearchAsync(_criteria with { Cursor = _nextCursor }, _queryCts.Token);
            foreach (var item in page.Items)
            {
                Items.Add(new AudioRowItem(item));
            }

            _nextCursor = page.NextCursor;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "续页加载失败");
        }
        finally
        {
            Loading = false;
            LoadMoreCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>UI 选择同步（ListView.SelectionChanged 调代码后端）。</summary>
    public void SyncSelection(IEnumerable<AudioRowItem> current)
    {
        SelectedItems.Clear();
        foreach (var row in current)
        {
            SelectedItems.Add(row);
        }

        var selected = SelectedItems.LastOrDefault();
        SelectedItem = selected;
        SelectionSummary = SelectedItems.Count switch
        {
            0 => string.Empty,
            1 => $"已选：{selected!.DisplayName}",
            _ => $"已选 {SelectedItems.Count} 项",
        };

        if (selected is not null)
        {
            SelectionChanged?.Invoke(this, selected);
        }
    }

    private void Audition(AudioRowItem? row)
    {
        if (row is not null)
        {
            ItemActivated?.Invoke(this, row);
        }
    }

    private async Task ToggleFavoriteAsync(AudioRowItem? row)
    {
        if (row is null)
        {
            return;
        }

        try
        {
            var next = !row.Favorite;
            await _host.Metadata.SetFavoriteAsync(row.Id, next, _queryCts.Token);
            row.Favorite = next;
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, $"收藏切换失败：{row.FileName}");
        }
    }

    private void CopyPath(AudioRowItem? row)
    {
        if (row is null)
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(row.Path);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "复制路径失败");
        }
    }

    private void OpenInExplorer(AudioRowItem? row)
    {
        if (row is null)
        {
            return;
        }

        var directory = System.IO.Path.GetDirectoryName(row.Path);
        if (string.IsNullOrEmpty(directory) || !System.IO.Directory.Exists(directory))
        {
            OpenInExplorerFailed?.Invoke(this, $"文件所在目录不存在：{directory}");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{row.Path}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "打开资源管理器失败");
            OpenInExplorerFailed?.Invoke(this, $"打开资源管理器失败：{ex.Message}");
        }
    }

    private void ShowDetail(AudioRowItem? row)
    {
        if (row is not null)
        {
            ShowDetailRequested?.Invoke(this, row);
        }
    }

    /// <summary>打开资源管理器失败（路径缺失）：由 MainViewModel 转状态栏。</summary>
    public event EventHandler<string>? OpenInExplorerFailed;

    public IEnumerable<AudioRowItem> SelectedOrEmpty()
        => SelectedItems.Count > 0 ? SelectedItems : (SelectedItem is not null ? [SelectedItem] : []);

    /// <summary>激活一行（双击/回车/键盘）：派生 ItemActivated 事件。</summary>
    public void Activate(AudioRowItem row) => ItemActivated?.Invoke(this, row);

    /// <summary>详情面板改了分类后就地更新列表行（避免整表重查导致选择被清空）。</summary>
    public void UpdateCategory(string audioFileId, string categoryText)
    {
        var row = Items.FirstOrDefault(r => string.Equals(r.Id, audioFileId, StringComparison.Ordinal));
        if (row is not null)
        {
            row.CategoryText = string.IsNullOrWhiteSpace(categoryText) ? "未分类" : categoryText;
        }
    }
}

/// <summary>泛型 RelayCommand（ItemActivated/ToggleFavorite 等带参数命令）。</summary>
public sealed class RelayCommand<T> : System.Windows.Input.ICommand
{
    private readonly Action<T?> _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action<T?> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        try
        {
            _execute(parameter is T typed ? typed : default);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "命令执行失败");
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
