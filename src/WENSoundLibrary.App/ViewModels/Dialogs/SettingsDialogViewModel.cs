using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Ai;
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
    private string _dataRoot = string.Empty;
    private string _dataUsageSummary = "统计中…";
    private string _dataRootHint = string.Empty;
    private int _unsupportedCount;
    private bool _isDataBusy;
    private string _aiModelSummary = string.Empty;
    private string _aiModelStatus = string.Empty;

    public SettingsDialogViewModel(AppHost host, UiSettings ui, int initialTabIndex = 0)
    {
        _host = host;
        Ui = ui;
        SelectedTabIndex = initialTabIndex;

        var asm = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        VersionText = asm is null ? "未知版本" : $"{asm.Major}.{asm.Minor}.{asm.Build}";
        _dataRoot = host.RootDirectory;
        DatabasePath = host.DatabasePath;
        LogsPath = host.LogsDirectory;
        UpdateDataRootHint();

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
        ChangeDataRootCommand = new RelayCommand(() => _ = ChangeDataRootAsync(), () => !IsDataBusy);
        ResetDataRootCommand = new RelayCommand(() => _ = ResetDataRootAsync(), () => !IsDataBusy && IsCustomRoot);
        ClearLogsCommand = new RelayCommand(ClearLogs, () => !IsDataBusy);
        ChooseEditorCommand = new RelayCommand(ChooseEditor);
        ClearEditorCommand = new RelayCommand(() => Ui.ExternalEditor = string.Empty);
        RefreshUsageCommand = new RelayCommand(RefreshUsage);

        _ = LoadSummaryAsync();
        _ = LoadIndexHealthAsync();
        RefreshUsage();
        RefreshAiModelState();
    }

    // ---- AI 识别（V10）----

    /// <summary>可选模型名（下拉框数据源）。</summary>
    public IReadOnlyList<string> AiModelNames { get; } = [.. AiModelCatalog.All.Select(m => m.Name)];

    /// <summary>当前模型在下拉框里的下标；切换时立即落库并生效。</summary>
    public int AiModelIndex
    {
        get
        {
            var current = _host.AiClassifier.Current;
            for (var i = 0; i < AiModelCatalog.All.Count; i++)
            {
                if (string.Equals(AiModelCatalog.All[i].Id, current.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }
        set
        {
            if (value < 0 || value >= AiModelCatalog.All.Count)
            {
                return;
            }

            var target = AiModelCatalog.All[value];
            if (string.Equals(target.Id, _host.AiClassifier.Current.Id, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _ = ApplyAiModelAsync(target);
        }
    }

    /// <summary>模型的一句话说明（类别数 / 速度 / 适合什么素材）。</summary>
    public string AiModelSummary
    {
        get => _aiModelSummary;
        private set => SetProperty(ref _aiModelSummary, value);
    }

    /// <summary>模型可用状态（缺少模型文件时在这里说清楚，而不是等识别时才报错）。</summary>
    public string AiModelStatus
    {
        get => _aiModelStatus;
        private set => SetProperty(ref _aiModelStatus, value);
    }

    private async Task ApplyAiModelAsync(AiModelInfo target)
    {
        try
        {
            await _host.SelectAiModelAsync(target.Id);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "切换 AI 模型失败");
        }

        RefreshAiModelState();
        OnPropertyChanged(nameof(AiModelIndex));
    }

    // ---- 外部编辑器（V10）----

    /// <summary>探测结果的说明文字：装了什么就直接说，没装就告诉用户还能手动选。</summary>
    public string EditorHint
    {
        get
        {
            var detected = ExternalEditorCatalog.Detect();
            return detected.Count == 0
                ? "没探测到常见编辑器（Audition / RX / Sound Forge / WaveLab / REAPER / Audacity）。可手动选择任意 exe；留空时右键菜单会提示去哪设置。"
                : "已探测到：" + string.Join("、", detected.Select(e => e.Name)) + "。留空则自动使用第一个。";
        }
    }

    /// <summary>当前外部编辑器路径（绑定到设置页的只读文本框）。</summary>
    public string ExternalEditorPath
    {
        get => Ui.ExternalEditor;
        set
        {
            if (string.Equals(Ui.ExternalEditor, value, StringComparison.Ordinal))
            {
                return;
            }

            Ui.ExternalEditor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EditorHint));
        }
    }

    public RelayCommand ChooseEditorCommand { get; }
    public RelayCommand ClearEditorCommand { get; }

    private void ChooseEditor()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择外部音频编辑器",
            Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() == true)
        {
            ExternalEditorPath = dialog.FileName;
        }
    }

    private void RefreshAiModelState()
    {
        var current = _host.AiClassifier.Current;
        AiModelSummary = $"{current.Summary}　·　{current.Note}";
        AiModelStatus = _host.AiClassifier.IsAvailable
            ? "模型已就绪（纯本地 CPU 推理，不上传音频）"
            : $"模型不可用：{_host.AiClassifier.UnavailableReason}";
    }

    public UiSettings Ui { get; }

    /// <summary>素材列表列显示开关。</summary>
    public IReadOnlyList<ColumnToggle> ColumnToggles { get; }

    public string VersionText { get; }

    /// <summary>当前数据根目录（可在本页更改，改后重启生效）。</summary>
    public string DataRoot
    {
        get => _dataRoot;
        private set
        {
            if (SetProperty(ref _dataRoot, value))
            {
                OnPropertyChanged(nameof(IsCustomRoot));
                UpdateDataRootHint();
            }
        }
    }

    public string DatabasePath { get; }

    public string LogsPath { get; }

    /// <summary>数据占用统计（数据库 / 日志 / 合计 + 所在磁盘可用空间）。</summary>
    public string DataUsageSummary
    {
        get => _dataUsageSummary;
        private set => SetProperty(ref _dataUsageSummary, value);
    }

    /// <summary>存储位置下方的一句提示（默认位置 / 自定义位置的不同说明）。</summary>
    public string DataRootHint
    {
        get => _dataRootHint;
        private set => SetProperty(ref _dataRootHint, value);
    }

    /// <summary>是否已把数据放在非默认目录（决定「恢复默认位置」是否可用）。</summary>
    public bool IsCustomRoot =>
        !string.Equals(
            _dataRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar),
            DataRootLocator.DefaultRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>搬迁 / 清理日志进行中：禁用相关按钮，避免重复点击。</summary>
    public bool IsDataBusy
    {
        get => _isDataBusy;
        private set
        {
            if (SetProperty(ref _isDataBusy, value))
            {
                ChangeDataRootCommand.RaiseCanExecuteChanged();
                ResetDataRootCommand.RaiseCanExecuteChanged();
                ClearLogsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public IReadOnlyList<string> DensityOptions { get; }

    public RelayCommand<string?> OpenFolderCommand { get; }
    public RelayCommand ResetDefaultsCommand { get; }
    public RelayCommand RefreshIndexHealthCommand { get; }
    public RelayCommand CleanUnsupportedCommand { get; }
    public RelayCommand ChangeDataRootCommand { get; }
    public RelayCommand ResetDataRootCommand { get; }
    public RelayCommand ClearLogsCommand { get; }
    public RelayCommand RefreshUsageCommand { get; }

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

    // ================= 存储位置（V9） =================

    /// <summary>刷新占用统计与磁盘可用空间。</summary>
    private void RefreshUsage()
    {
        try
        {
            var (db, logs, total) = DataRootLocator.MeasureUsage(_host.RootDirectory);
            var drive = string.Empty;
            try
            {
                var rootPath = System.IO.Path.GetPathRoot(_host.RootDirectory);
                if (!string.IsNullOrEmpty(rootPath))
                {
                    var info = new System.IO.DriveInfo(rootPath);
                    drive = $"　｜　{info.Name.TrimEnd('\\')} 可用 {DataRootLocator.FormatSize(info.AvailableFreeSpace)}";
                }
            }
            catch
            {
                // 盘符信息取不到就只显示占用
            }

            DataUsageSummary =
                $"数据库 {DataRootLocator.FormatSize(db)}　·　日志 {DataRootLocator.FormatSize(logs)}　·　" +
                $"合计 {DataRootLocator.FormatSize(total)}{drive}";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "统计数据目录占用失败");
            DataUsageSummary = "统计失败";
        }
    }

    private void UpdateDataRootHint()
    {
        DataRootHint = IsCustomRoot
            ? "数据存放在自定义位置。素材文件本身不受影响；移动硬盘未连接时会自动退回默认目录并提示。"
            : "默认位置在系统盘的用户目录下。素材库较大时可改到其他磁盘（例如 D:\\），不占系统盘空间。";
    }

    private async Task ChangeDataRootAsync()
    {
        var picked = PickFolder(_host.RootDirectory);
        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        var targetDb = DataRootLocator.DatabaseOf(picked);
        if (System.IO.File.Exists(targetDb))
        {
            // 目标目录已有一个库：不覆盖、不合并，只问要不要直接切过去。
            var use = System.Windows.MessageBox.Show(
                $"这个文件夹里已经有一个素材库：\n{targetDb}\n\n" +
                "要直接切换到它吗？\n当前库不会被删除，随时可以切回来。",
                "该位置已有素材库",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question);
            if (use != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            ApplyOutcome(DataRootMigrator.UseExisting(_host.RootDirectory, picked));
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            $"将把数据库与日志复制到：\n{picked}\n\n" +
            "· 素材音频文件不会被移动或删除\n" +
            "· 旧位置的文件会保留，确认新位置正常后可自行删除\n" +
            "· 复制完成后应用会自动重启\n\n是否继续？",
            "更改数据存放位置",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        await RunMigrationAsync(
            "正在生成数据库快照…",
            (progress, ct) => DataRootMigrator.MigrateAsync(_host, picked, progress, ct));
    }

    private async Task ResetDataRootAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            $"将把数据搬回默认位置：\n{DataRootLocator.DefaultRoot}\n\n" +
            "当前自定义位置的文件会保留，确认无误后可自行删除。\n复制完成后应用会自动重启。\n\n是否继续？",
            "恢复默认数据位置",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        await RunMigrationAsync(
            "正在生成数据库快照…",
            (progress, ct) => DataRootMigrator.ResetToDefaultAsync(_host, progress, ct));
    }

    private async Task RunMigrationAsync(
        string initialStatus,
        Func<IProgress<string>?, System.Threading.CancellationToken, Task<DataRootMigrationOutcome>> action)
    {
        IsDataBusy = true;
        DataUsageSummary = initialStatus;
        try
        {
            var progress = new Progress<string>(text => DataUsageSummary = text);
            var outcome = await action(progress, System.Threading.CancellationToken.None);
            ApplyOutcome(outcome);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "更改数据位置失败");
            DataUsageSummary = $"更改失败：{ex.Message}";
        }
        finally
        {
            IsDataBusy = false;
            RefreshUsage();
        }
    }

    private void ApplyOutcome(DataRootMigrationOutcome outcome)
    {
        if (!outcome.Success)
        {
            DataUsageSummary = outcome.Message.Replace("\n", " ");
            System.Windows.MessageBox.Show(
                outcome.Message, "更改数据位置", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        var restart = System.Windows.MessageBox.Show(
            outcome.Message + "\n\n现在重启应用？",
            "更改数据位置",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Information);
        if (restart == System.Windows.MessageBoxResult.Yes)
        {
            RestartApplication();
        }
        else
        {
            DataRoot = outcome.NewRoot ?? DataRoot;
            DataUsageSummary = "已保存新位置，下次启动生效。";
        }
    }

    /// <summary>选择文件夹（用系统对话框，支持任意磁盘与网络位置）。</summary>
    private static string? PickFolder(string startPath)
    {
        try
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择数据存放位置（建议单独建一个空文件夹，例如 D:\\WEN Sound Library）",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = System.IO.Directory.Exists(startPath) ? startPath : string.Empty,
            };
            return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
                ? dialog.SelectedPath
                : null;
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "选择文件夹失败");
            return null;
        }
    }

    /// <summary>
    /// 搬迁后自动重启：先拉起新进程（带 --restart 等旧实例释放单实例锁），再关闭当前进程。
    /// 用 dotnet run 启动时没有可执行文件路径，退回“请手动重新打开”的提示。
    /// </summary>
    private static void RestartApplication()
    {
        var exe = Environment.ProcessPath;
        var canLaunch = !string.IsNullOrEmpty(exe) &&
                        !string.Equals(System.IO.Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase);
        if (canLaunch)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe!)
                {
                    UseShellExecute = true,
                    WorkingDirectory = AppContext.BaseDirectory,
                    Arguments = "--restart",
                });
            }
            catch (Exception ex)
            {
                AppReports.Report(ex, "自动重启失败");
                canLaunch = false;
            }
        }

        if (!canLaunch)
        {
            System.Windows.MessageBox.Show(
                "数据位置已切换，请手动重新打开应用。", "更改数据位置",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }

        System.Windows.Application.Current?.Shutdown();
    }

    private void ClearLogs()
    {
        var confirm = System.Windows.MessageBox.Show(
            "将删除日志目录里的历史日志文件。\n正在写入的当前日志会保留。\n\n素材与数据库不受影响，是否继续？",
            "清理日志",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var freed = DataRootMigrator.ClearLogs(_host.RootDirectory);
            RefreshUsage();
            DataUsageSummary += $"　（已清理日志 {DataRootLocator.FormatSize(freed)}）";
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "清理日志失败");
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
