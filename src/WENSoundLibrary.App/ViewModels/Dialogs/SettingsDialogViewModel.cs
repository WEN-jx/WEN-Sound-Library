using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>快捷键一览行。</summary>
public sealed record ShortcutRow(string Keys, string Action);

/// <summary>列显示开关（设置 → 外观）。</summary>
public sealed class ColumnToggle : ObservableObject
{
    private readonly UiSettings _ui;

    public ColumnToggle(UiSettings ui, string key, string label)
    {
        _ui = ui;
        Key = key;
        Label = label;
    }

    public string Key { get; }
    public string Label { get; }

    public bool IsVisible
    {
        get => _ui.IsColumnVisible(Key);
        set
        {
            if (_ui.IsColumnVisible(Key) == value)
            {
                return;
            }

            _ui.SetColumnVisible(Key, value);
            OnPropertyChanged();
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsVisible));
}

/// <summary>
/// 设置窗口 VM（UI 3.0 新增）。
/// 分四个页签：外观 / 播放与交互 / 数据与信息 / 快捷键。
/// 所有开关都落到 <see cref="UiSettings"/>（写入既有 app_settings 键值表，不改数据库结构），
/// 不存在"摆设开关"——每个选项都真实改变界面行为。
/// </summary>
public sealed class SettingsDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private string _librarySummary = "读取中…";
    private string _fileSummary = "读取中…";
    private string _categorySummary = "读取中…";
    private string _indexHealthSummary = "检查中…";
    private int _unsupportedCount;

    public SettingsDialogViewModel(AppHost host, UiSettings ui, int initialTabIndex = 0)
    {
        _host = host;
        Ui = ui;
        SelectedTabIndex = initialTabIndex;

        var asm = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        VersionText = asm is null ? "未知版本" : $"{asm.Major}.{asm.Minor}.{asm.Build}";
        DataRoot = host.RootDirectory;
        DatabasePath = host.DatabasePath;
        LogsPath = host.LogsDirectory;

        DensityOptions = UiSettings.DensityOptions;
        ColumnToggles = [.. UiSettings.Columns.Select(c => new ColumnToggle(ui, c.Key, c.Label))];
        OpenFolderCommand = new RelayCommand<string?>(OpenFolder);
        ResetDefaultsCommand = new RelayCommand(() =>
        {
            Ui.ResetToDefaults();
            foreach (var toggle in ColumnToggles)
            {
                toggle.Refresh();
            }

            OnPropertyChanged(nameof(DensityIndex));
        });
        RefreshIndexHealthCommand = new RelayCommand(() => _ = LoadIndexHealthAsync());
        CleanUnsupportedCommand = new RelayCommand(() => _ = CleanUnsupportedAsync());

        _ = LoadSummaryAsync();
        _ = LoadIndexHealthAsync();
    }

    public UiSettings Ui { get; }

    /// <summary>素材列表列显示开关。</summary>
    public IReadOnlyList<ColumnToggle> ColumnToggles { get; }

    public string VersionText { get; }
    public string DataRoot { get; }
    public string DatabasePath { get; }
    public string LogsPath { get; }

    public IReadOnlyList<string> DensityOptions { get; }

    public RelayCommand<string?> OpenFolderCommand { get; }
    public RelayCommand ResetDefaultsCommand { get; }
    public RelayCommand RefreshIndexHealthCommand { get; }
    public RelayCommand CleanUnsupportedCommand { get; }

    /// <summary>本次设置窗口里是否真的清理过索引——主窗口据此决定要不要重新加载列表与导航计数。</summary>
    public bool IndexCleaned { get; private set; }

    /// <summary>「数据与信息」页的索引健康摘要（垃圾索引数量 + 扩展名分布）。</summary>
    public string IndexHealthSummary
    {
        get => _indexHealthSummary;
        private set => SetProperty(ref _indexHealthSummary, value);
    }

    public bool HasUnsupported => _unsupportedCount > 0;

    private int _selectedTabIndex;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    /// <summary>行高档位（0 紧凑 / 1 标准 / 2 宽松），与设置页下拉框绑定。</summary>
    public int DensityIndex
    {
        get => Ui.DensityIndex;
        set
        {
            if (Ui.DensityIndex == value)
            {
                return;
            }

            Ui.DensityIndex = value;
            OnPropertyChanged();
        }
    }

    public string LibrarySummary
    {
        get => _librarySummary;
        private set => SetProperty(ref _librarySummary, value);
    }

    public string FileSummary
    {
        get => _fileSummary;
        private set => SetProperty(ref _fileSummary, value);
    }

    public string CategorySummary
    {
        get => _categorySummary;
        private set => SetProperty(ref _categorySummary, value);
    }

    /// <summary>快捷键一览（与主窗口实际按键处理保持一致）。</summary>
    public IReadOnlyList<ShortcutRow> Shortcuts { get; } =
    [
        new("Ctrl + F  或  /", "聚焦搜索框"),
        new("空格", "播放 / 暂停当前试听"),
        new("Enter", "试听选中素材"),
        new("↑ / ↓", "上一条 / 下一条（可在设置中关闭自动试听）"),
        new("Esc", "停止播放"),
        new("F", "切换选中素材的收藏状态"),
        new("Ctrl + A", "全选当前列表"),
        new("Ctrl + E", "批量编辑选中素材"),
        new("Ctrl + R", "批量重命名选中素材"),
        new("Ctrl + T", "打开任务中心"),
        new("Ctrl + D", "显示 / 隐藏右侧详情面板"),
        new("双击素材行", "试听该素材"),
        new("右键素材行", "试听 / 收藏 / 打开所在文件夹 / 复制路径 / 查看详情"),
    ];

    private async Task LoadSummaryAsync()
    {
        try
        {
            var libraries = await _host.LibraryService.ListLibrariesAsync();
            LibrarySummary = libraries.Count == 0
                ? "尚未添加音效库"
                : $"{libraries.Count} 个";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取音效库数量失败");
            LibrarySummary = "读取失败";
        }

        try
        {
            var total = await _host.Search.CountAsync(new AudioSearchQuery(), System.Threading.CancellationToken.None);
            FileSummary = $"{total} 个素材";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取素材总数失败");
            FileSummary = "读取失败";
        }

        try
        {
            var categories = await _host.Metadata.ListCategoriesAsync(System.Threading.CancellationToken.None);
            CategorySummary = $"{categories.Count} 个";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取分类数量失败");
            CategorySummary = "读取失败";
        }
    }

    /// <summary>读取全库「垃圾索引」数量与扩展名分布，显示在设置 → 数据与信息页。</summary>
    private async Task LoadIndexHealthAsync()
    {
        try
        {
            var stats = await _host.AudioFileRepo.CountUnsupportedAsync(
                null, System.Threading.CancellationToken.None);
            _unsupportedCount = stats.Total;
            OnPropertyChanged(nameof(HasUnsupported));
            IndexHealthSummary = stats.IsEmpty
                ? stats.ToSummary()
                : stats.ToSummary() + "——只占索引、不占磁盘";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取索引健康状态失败");
            IndexHealthSummary = "读取失败";
        }
    }

    /// <summary>设置页内的清理入口：范围是全库，与主窗口「菜单 → 清理非音频索引…」同一套逻辑。</summary>
    private async Task CleanUnsupportedAsync()
    {
        try
        {
            var stats = await _host.AudioFileRepo.CountUnsupportedAsync(
                null, System.Threading.CancellationToken.None);
            if (stats.IsEmpty)
            {
                IndexHealthSummary = "没有垃圾索引——无需清理。";
                return;
            }

            var confirm = System.Windows.MessageBox.Show(
                $"全库共 {stats.ToSummary()}\n\n" +
                "资源分叉是 macOS 拷盘时生成的 ._xxx 元数据文件；非音频扩展名则是旧版扫描误把 " +
                ".sfk（Sound Forge 波形缓存）、.hdp/.h2（Cubase 峰值）、.url/.txt/.pdf 等当成音频加入的记录。\n" +
                "清理只删除数据库索引，不会删除磁盘上的任何文件。\n\n是否继续？",
                "清理垃圾索引",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);
            if (confirm != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            IndexHealthSummary = $"正在清理 {stats.Total:N0} 条…";
            var deleted = await _host.AudioFileRepo.DeleteUnsupportedAsync(
                null, System.Threading.CancellationToken.None);
            IndexCleaned = true;
            _unsupportedCount = 0;
            OnPropertyChanged(nameof(HasUnsupported));
            IndexHealthSummary = $"已清理 {deleted:N0} 条垃圾索引（磁盘文件未被改动）。";
            await LoadSummaryAsync();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "清理垃圾索引失败");
            IndexHealthSummary = $"清理失败：{ex.Message}";
        }
    }

    private void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (!System.IO.Directory.Exists(path))
            {
                System.IO.Directory.CreateDirectory(path);
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "打开目录失败");
        }
    }
}
