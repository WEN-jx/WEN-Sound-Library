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
        BitDepthText = item.BitDepth is > 0 ? $"{item.BitDepth} bit" : "--";
        BitrateText = item.Bitrate is > 0 ? $"{(item.Bitrate.Value / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} kbps" : "--";
        CodecText = string.IsNullOrWhiteSpace(item.Codec) ? "--" : item.Codec!.ToUpperInvariant();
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
    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    public string SizeText { get; }
    public string Format { get; }
    public string SampleRateText
    {
        get => _sampleRateText;
        private set => SetProperty(ref _sampleRateText, value);
    }

    public string ChannelsText
    {
        get => _channelsText;
        private set => SetProperty(ref _channelsText, value);
    }

    public string BitDepthText
    {
        get => _bitDepthText;
        private set => SetProperty(ref _bitDepthText, value);
    }

    public string BitrateText
    {
        get => _bitrateText;
        private set => SetProperty(ref _bitrateText, value);
    }

    public string CodecText
    {
        get => _codecText;
        private set => SetProperty(ref _codecText, value);
    }

    public string TagsText { get; }
    public string StateBadge { get; }

    private string _durationText = "--";
    private string _sampleRateText = "--";
    private string _channelsText = "--";
    private string _bitDepthText = "--";
    private string _bitrateText = "--";
    private string _codecText = "--";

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

    private bool _checked;

    /// <summary>行首勾选框状态（V7：与 ListView 选择双向同步，勾选即选中，供批量操作使用）。</summary>
    public bool IsChecked
    {
        get => _checked;
        set => SetProperty(ref _checked, value);
    }

    /// <summary>
    /// 用重新探测回写的技术信息就地刷新本行（V7「计算信息」）：保留勾选与滚动位置，不整表重查。
    /// </summary>
    public void RefreshTechnicalInfo(
        double? durationMs, int? sampleRate, int? channels, int? bitDepth, int? bitrate, string? codec)
    {
        DurationText = durationMs is > 0
            ? Converters.MsToTimeTextConverter.Format((long)Math.Round(durationMs.Value))
            : "--";
        SampleRateText = sampleRate is > 0 ? $"{sampleRate} Hz" : "--";
        ChannelsText = channels is > 0 ? channels.Value.ToString() : "--";
        BitDepthText = bitDepth is > 0 ? $"{bitDepth} bit" : "--";
        BitrateText = bitrate is > 0
            ? $"{(bitrate.Value / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} kbps"
            : "--";
        CodecText = string.IsNullOrWhiteSpace(codec) ? "--" : codec!.ToUpperInvariant();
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
        StopPlaybackCommand = new RelayCommand(() => StopPlaybackRequested?.Invoke(this, EventArgs.Empty));
        ToggleFavoriteCommand = new RelayCommand<AudioRowItem>(row => _ = ToggleFavoriteAsync(row));
        CopyPathCommand = new RelayCommand<AudioRowItem>(CopyPath);
        CopyFileNameCommand = new RelayCommand<AudioRowItem>(CopyFileName);
        CopyFileCommand = new RelayCommand<AudioRowItem>(CopyFiles);
        OpenInExplorerCommand = new RelayCommand<AudioRowItem>(OpenInExplorer);
        OpenFileCommand = new RelayCommand<AudioRowItem>(row => ShellOpen(row, null));
        OpenWithCommand = new RelayCommand<AudioRowItem>(row => ShellOpen(row, "openas"));
        OpenInEditorCommand = new RelayCommand<AudioRowItem>(OpenInEditor);
        ShowPropertiesCommand = new RelayCommand<AudioRowItem>(row => ShellOpen(row, "properties"));
        ShowDetailCommand = new RelayCommand<AudioRowItem>(ShowDetail);
        RequestRenameCommand = new RelayCommand<AudioRowItem>(_ => RenameRequested?.Invoke(this, EventArgs.Empty));
        RequestBatchEditCommand = new RelayCommand<AudioRowItem>(_ => BatchEditRequested?.Invoke(this, EventArgs.Empty));
        RequestComputeInfoCommand = new RelayCommand<AudioRowItem>(_ => ComputeInfoRequested?.Invoke(this, EventArgs.Empty));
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

    /// <summary>停止试听（右键菜单）。实际停止由 MainViewModel 转发给播放器。</summary>
    public RelayCommand StopPlaybackCommand { get; }
    public RelayCommand<AudioRowItem> ToggleFavoriteCommand { get; }
    public RelayCommand<AudioRowItem> CopyPathCommand { get; }
    public RelayCommand<AudioRowItem> CopyFileNameCommand { get; }
    public RelayCommand<AudioRowItem> CopyFileCommand { get; }
    public RelayCommand<AudioRowItem> OpenInExplorerCommand { get; }
    public RelayCommand<AudioRowItem> OpenFileCommand { get; }
    public RelayCommand<AudioRowItem> OpenWithCommand { get; }

    /// <summary>右键"用外部编辑器打开"（V10）：交给 Audition / RX / Audacity 等，补上"处理"这一环。</summary>
    public RelayCommand<AudioRowItem> OpenInEditorCommand { get; }
    public RelayCommand<AudioRowItem> ShowPropertiesCommand { get; }
    public RelayCommand<AudioRowItem> ShowDetailCommand { get; }

    /// <summary>右键“重命名…”：由 MainViewModel 打开重命名对话框（复用当前选择）。</summary>
    public RelayCommand<AudioRowItem> RequestRenameCommand { get; }

    /// <summary>右键“编辑标签 / 分类…”：由 MainViewModel 打开批量编辑对话框。</summary>
    public RelayCommand<AudioRowItem> RequestBatchEditCommand { get; }

    /// <summary>右键“计算技术信息”：由 MainViewModel 对当前勾选/选中项重算六项元数据。</summary>
    public RelayCommand<AudioRowItem> RequestComputeInfoCommand { get; }
    public RelayCommand LoadMoreCommand { get; }

    /// <summary>请求停止试听。</summary>
    public event EventHandler? StopPlaybackRequested;

    /// <summary>请求打开重命名对话框。</summary>
    public event EventHandler? RenameRequested;

    /// <summary>请求打开批量编辑对话框。</summary>
    public event EventHandler? BatchEditRequested;

    /// <summary>请求对当前勾选/选中项计算技术信息（右键菜单）。</summary>
    public event EventHandler? ComputeInfoRequested;

    /// <summary>表头全选框点击请求（true=全选当前已加载行 / false=全不选）；由视图执行 ListView 选择。</summary>
    public event EventHandler<bool>? SelectAllRequested;

    private bool? _allChecked;

    /// <summary>表头全选框三态：true=已加载行全选 / false=全不选 / null=部分选中（显示 indeterminate）。</summary>
    public bool? AllChecked
    {
        get => _allChecked;
        private set => SetProperty(ref _allChecked, value);
    }

    /// <summary>表头全选框点击：未全选 → 全选；已全选 → 全不选。</summary>
    public void ToggleSelectAll()
    {
        if (Items.Count == 0)
        {
            return;
        }

        SelectAllRequested?.Invoke(this, AllChecked != true);
    }

    /// <summary>按 Items 中各行勾选状态重算表头三态。</summary>
    private void UpdateAllChecked()
    {
        if (Items.Count == 0)
        {
            AllChecked = false;
            return;
        }

        var checkedCount = 0;
        foreach (var row in Items)
        {
            if (row.IsChecked)
            {
                checkedCount++;
            }
        }

        AllChecked = checkedCount == 0 ? false : checkedCount == Items.Count ? true : null;
    }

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
        AllChecked = false;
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

            // 续页新行默认未勾选：原为“全选”时降级为部分选中，表头三态保持准确。
            if (AllChecked == true)
            {
                UpdateAllChecked();
            }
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

    /// <summary>UI 选择同步（ListView.SelectionChanged 调代码后端）：同步行首勾选框与表头全选三态。</summary>
    public void SyncSelection(IEnumerable<AudioRowItem> current)
    {
        var selected = current.ToList();
        var selectedIds = selected.Count > 0
            ? selected.Select(r => r.Id).ToHashSet(StringComparer.Ordinal)
            : [];

        foreach (var row in Items)
        {
            var next = selectedIds.Contains(row.Id);
            if (row.IsChecked != next)
            {
                row.IsChecked = next;
            }
        }

        SelectedItems.Clear();
        foreach (var row in selected)
        {
            SelectedItems.Add(row);
        }

        var last = selected.LastOrDefault();
        SelectedItem = last;
        SelectionSummary = SelectedItems.Count switch
        {
            0 => string.Empty,
            1 => $"已选：{last!.DisplayName}",
            _ => $"已选 {SelectedItems.Count} 项",
        };

        UpdateAllChecked();

        if (last is not null)
        {
            SelectionChanged?.Invoke(this, last);
        }
    }

    /// <summary>
    /// 「计算信息」回写后就地刷新已加载行（V7）：只更新技术信息六列的文本，
    /// 不动勾选/选中/滚动位置；未加载的行下次查询时自然带新值。
    /// </summary>
    public void ApplyProbeResults(IReadOnlyList<WENSoundLibrary.Core.Audio.ProbeComputeFileResult> results)
    {
        if (results.Count == 0)
        {
            return;
        }

        var byId = new Dictionary<string, WENSoundLibrary.Core.Audio.ProbeComputeFileResult>(StringComparer.Ordinal);
        foreach (var result in results)
        {
            byId[result.Id] = result;
        }

        foreach (var row in Items)
        {
            if (byId.TryGetValue(row.Id, out var result))
            {
                row.RefreshTechnicalInfo(
                    result.DurationMs, result.SampleRate, result.Channels,
                    result.BitDepth, result.Bitrate, result.Codec);
            }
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

    /// <summary>
    /// 右键命令的作用目标：多选时作用于全部已选行，单选时作用于右键点中的行。
    /// 避免“只处理右键那一行”在多选场景下丢失其他文件。
    /// </summary>
    private IReadOnlyList<AudioRowItem> TargetsOf(AudioRowItem? row)
    {
        if (SelectedItems.Count > 0)
        {
            return SelectedItems.ToList();
        }

        return row is not null ? [row] : SelectedOrEmpty().ToList();
    }

    private void CopyPath(AudioRowItem? row) => CopyText(TargetsOf(row).Select(r => r.Path), "复制路径失败");

    private void CopyFileName(AudioRowItem? row) => CopyText(TargetsOf(row).Select(r => r.FileName), "复制文件名失败");

    private void CopyText(IEnumerable<string> values, string errorLabel)
    {
        var text = string.Join(Environment.NewLine, values.Where(v => !string.IsNullOrWhiteSpace(v)));
        if (text.Length == 0)
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, errorLabel);
        }
    }

    /// <summary>把选中的真实文件放进剪贴板（可粘贴到资源管理器/DAW）。</summary>
    private void CopyFiles(AudioRowItem? row)
    {
        var files = TargetsOf(row)
            .Select(r => r.Path)
            .Where(p => !string.IsNullOrWhiteSpace(p) && System.IO.File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            OpenInExplorerFailed?.Invoke(this, "文件不存在，无法复制。");
            return;
        }

        try
        {
            var collection = new System.Collections.Specialized.StringCollection();
            collection.AddRange(files.ToArray());
            System.Windows.Clipboard.SetFileDropList(collection);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "复制文件失败");
        }
    }

    private void OpenInExplorer(AudioRowItem? row)
    {
        var target = TargetsOf(row).FirstOrDefault();
        if (target is null)
        {
            return;
        }

        var path = target.Path;
        var directory = System.IO.Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || !System.IO.Directory.Exists(directory))
        {
            OpenInExplorerFailed?.Invoke(this, $"文件所在目录不存在：{directory}");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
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

    /// <summary>
    /// 交给 Windows Shell：默认程序打开 / “打开方式…” / 文件属性。
    /// verb 为 null 时用默认程序；"openas" 弹出“打开方式”；"properties" 弹出文件属性对话框。
    /// </summary>
    private void ShellOpen(AudioRowItem? row, string? verb)
    {
        var target = TargetsOf(row).FirstOrDefault();
        if (target is null)
        {
            return;
        }

        if (!System.IO.File.Exists(target.Path))
        {
            OpenInExplorerFailed?.Invoke(this, $"文件不存在：{target.Path}");
            return;
        }

        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo(target.Path) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(verb))
            {
                startInfo.Verb = verb;
            }

            System.Diagnostics.Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "打开文件失败");
            OpenInExplorerFailed?.Invoke(this, $"打开文件失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 用外部编辑器打开选中文件。未指定时自动用探测到的第一个（Audition &gt; RX &gt; Sound Forge…），
    /// 一个都没装则提示去哪设置，绝不悄悄失败。
    /// </summary>
    private void OpenInEditor(AudioRowItem? row)
    {
        var targets = TargetsOf(row).Select(r => r.Path).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var editor = Ui.ExternalEditor;
        if (string.IsNullOrWhiteSpace(editor))
        {
            editor = ExternalEditorCatalog.Detect().FirstOrDefault()?.Path ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(editor))
        {
            OpenInExplorerFailed?.Invoke(
                this, "未找到外部编辑器：可在 设置 → 播放与交互 → 外部编辑器 指定（Audition / RX / Audacity / Sound Forge…）");
            return;
        }

        if (!ExternalEditorCatalog.TryOpen(editor, targets, out var error))
        {
            OpenInExplorerFailed?.Invoke(this, $"用编辑器打开失败：{error}");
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
