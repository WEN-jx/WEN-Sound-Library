using System.IO;
using System.Windows;
using Microsoft.Win32;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.ViewModels.Dialogs;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Import;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Platform;
using WENSoundLibrary.Core.Rename;
using WENSoundLibrary.Core.Scan;
using WENSoundLibrary.Core.Search;

namespace WENSoundLibrary.App.ViewModels;

/// <summary>
/// 总装 VM：导航 / 搜索 / 列表 / 详情 / 试听 / 状态栏 六个子 VM 的协作中心；
/// 对话框与菜单命令也在此装配（窗口由 MainWindow 代码后端持有）。
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppHost _host;
    private CancellationTokenSource _scanCts = new();
    private bool _importing;
    private ProbeComputeReport? _lastProbeReport;
    private Views.Dialogs.ProbeReportWindow? _probeReportWindow;

    public MainViewModel(AppHost host)
    {
        _host = host;
        Ui = new UiSettings(host.SettingsRepo);
        Nav = new LibraryNavViewModel(host);
        Search = new SearchPanelViewModel();
        List = new FileListViewModel(host, Ui);
        Detail = new DetailViewModel(host);
        Player = new PlayerViewModel(host, List);
        Status = new StatusBarViewModel(host);

        Nav.SelectionChanged += OnNavSelection;
        Nav.RescanRequested += OnRescanRequested;
        Nav.AddLibraryRequested += OnAddLibraryRequested;
        Nav.RemoveLibraryRequested += OnRemoveLibraryRequested;
        Nav.OpenInExplorerFailed += (_, message) => Status.Show(message);
        Search.CriteriaChanged += async (_, _) => await ReloadListAsync();
        List.ItemActivated += OnItemActivated;
        List.SelectionChanged += OnSelectedChanged;
        List.ShowDetailRequested += OnShowDetailRequested;
        List.OpenInExplorerFailed += (_, message) => Status.Show(message);
        // 右键菜单：停止试听 / 重命名 / 编辑标签分类（复用既有对话框与当前选择）
        List.StopPlaybackRequested += (_, _) => Player.StopCommand.Execute(null);
        List.RenameRequested += (_, _) => OpenRenameDialog();
        List.BatchEditRequested += (_, _) => OpenBatchEditDialog();
        List.ComputeInfoRequested += (_, _) => ComputeInfoAsync();
        Player.StatusMessage += (_, message) => Status.Show(message);
        host.PlatformStateChanged += OnPlatformStateChanged;
        host.PlatformNotice += OnPlatformNotice;
        Detail.CollapseToggled += (_, _) => ToggleDetailCollapse();
        Detail.CategoryChanged += (_, _) => List.UpdateCategory(Detail.LocalId, Detail.CategoryName);
        SearchPanelViewModel.Attach(Search);

        AddLibraryCommand = new RelayCommand(OpenAddLibraryDialog);
        ImportSoundCleanerCommand = new RelayCommand(ImportSoundCleanerAsync);
        BatchEditCommand = new RelayCommand(OpenBatchEditDialog);
        RenameCommand = new RelayCommand(OpenRenameDialog);
        OrganizeCommand = new RelayCommand(OpenOrganizeDialog);
        AiClassifyCommand = new RelayCommand(OpenAiClassifyDialog);
        ComputeInfoCommand = new RelayCommand(ComputeInfoAsync);
        CleanUnsupportedCommand = new RelayCommand(CleanUnsupportedAsync);
        ProbeReportCommand = new RelayCommand(() => ShowProbeReport(activate: true), () => _lastProbeReport is not null);
        TaskCenterCommand = new RelayCommand(OpenTaskCenterDialog);
        SettingsCommand = new RelayCommand(OpenSettingsDialog);
        AboutCommand = new RelayCommand(OpenAboutDialog);
        CreateBackupCommand = new RelayCommand(CreateBackupAsync);
        RestoreBackupCommand = new RelayCommand(RestoreBackupAsync);
        CancelScanCommand = new RelayCommand(CancelScan, () => Status.Scanning);
        SearchFocusCommand = new RelayCommand(() => FocusSearchRequested?.Invoke(this, EventArgs.Empty));
        ToggleDetailCollapseCommand = new RelayCommand(() => ToggleDetailCollapse());
        OpenCurrentFolderCommand = new RelayCommand(() => Nav.OpenInExplorerCommand.Execute(null));
    }

    public LibraryNavViewModel Nav { get; }

    /// <summary>界面偏好（设置窗口读写）。</summary>
    public UiSettings Ui { get; }
    public SearchPanelViewModel Search { get; }
    public FileListViewModel List { get; }
    public DetailViewModel Detail { get; }
    public PlayerViewModel Player { get; }
    public StatusBarViewModel Status { get; }

    public RelayCommand AddLibraryCommand { get; }
    public RelayCommand ImportSoundCleanerCommand { get; }
    public RelayCommand BatchEditCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand OrganizeCommand { get; }
    public RelayCommand AiClassifyCommand { get; }
    public RelayCommand ComputeInfoCommand { get; }
    public RelayCommand CleanUnsupportedCommand { get; }
    public RelayCommand ProbeReportCommand { get; }
    public RelayCommand TaskCenterCommand { get; }
    public RelayCommand SettingsCommand { get; }
    public RelayCommand AboutCommand { get; }
    public RelayCommand CreateBackupCommand { get; }
    public RelayCommand RestoreBackupCommand { get; }
    public RelayCommand CancelScanCommand { get; }
    public RelayCommand SearchFocusCommand { get; }
    public RelayCommand ToggleDetailCollapseCommand { get; }
    public RelayCommand OpenCurrentFolderCommand { get; }

    public event EventHandler? FocusSearchRequested;

    // ---- 当前范围标题（工具栏"标识 · 页面名"）----
    private string _scopeTitle = "全部文件";

    /// <summary>当前导航范围名称（全部文件/收藏/分类名/库名/文件夹名）。</summary>
    public string ScopeTitle
    {
        get => _scopeTitle;
        private set => SetProperty(ref _scopeTitle, value);
    }

    // ---- 详情面板列宽（§2/§7：支持收起与展开）----
    private bool _detailCollapsed;
    private bool _detailAutoCollapsed;

    public bool DetailCollapsed
    {
        get => _detailCollapsed;
        private set
        {
            if (SetProperty(ref _detailCollapsed, value))
            {
                OnPropertyChanged(nameof(DetailColumnWidth));
            }
        }
    }

    public System.Windows.GridLength DetailColumnWidth =>
        _detailCollapsed ? new System.Windows.GridLength(30) : new System.Windows.GridLength(320);

    private bool _userOverrodeDetailLayout;

    /// <summary>
    /// 手动收起/展开。一旦用户手动操作过，就不再让窄窗口自适应接管（避免"我刚展开又被自动收回去"）。
    /// </summary>
    private void ToggleDetailCollapse()
    {
        _userOverrodeDetailLayout = true;
        _detailAutoCollapsed = false;
        DetailCollapsed = !DetailCollapsed;
    }

    /// <summary>
    /// 窄窗口自适应：窗口小于 1080px 时自动收起详情面板，把宽度让给素材列表；
    /// 窗口回到阈值以上时自动还原（仅还原"自动收起"的那一次，不覆盖用户手动操作）。
    /// 可在设置窗口关闭该行为。收起后右侧仍留一条窄条可随时展开。
    /// </summary>
    public void ApplyResponsiveLayout(double windowWidth)
    {
        if (!Ui.AutoCollapseDetail || _userOverrodeDetailLayout)
        {
            return;
        }

        const double Threshold = 1080;
        if (windowWidth < Threshold && !DetailCollapsed)
        {
            DetailCollapsed = true;
            _detailAutoCollapsed = true;
        }
        else if (windowWidth >= Threshold && _detailAutoCollapsed)
        {
            DetailCollapsed = false;
            _detailAutoCollapsed = false;
        }
    }

    public async Task InitializeAsync()
    {
        await Ui.LoadAsync();
        await Nav.LoadAsync();
        await ReloadListAsync();
        Status.UpdatePlatformState(_host.Gateway.State);

        // UI 3.0 修复：旧版本添加的库可能从未扫描过（列表为空）。
        // 启动后对"从未扫描且目录仍存在"的库补一次首次扫描，用户不必再手动点「重新扫描」。
        _ = ScanNeverScannedLibrariesAsync();
    }

    private async Task ScanNeverScannedLibrariesAsync()
    {
        IReadOnlyList<SoundLibrary> libraries;
        try
        {
            libraries = await _host.LibraryService.ListLibrariesAsync();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取音效库列表失败");
            return;
        }

        foreach (var library in libraries.Where(l => l.LastScanAtMs is null && Directory.Exists(l.RootPath)))
        {
            if (Status.Scanning)
            {
                break;
            }

            await RunScanAsync(library.Id);
        }
    }

    // ---- 组合查询：导航范围 + 搜索面板条件 ----
    private AudioSearchQuery BuildQuery()
    {
        var criteria = Search.BuildCriteria();
        var selected = Nav.SelectedNode;
        IReadOnlyList<string>? libraryIds = null;
        string? folderPrefix = null;
        string? categoryId = null;
        bool? favorite = null;

        // 「仅收藏」筛选与导航范围叠加（例：在某个分类中只看收藏）
        if (criteria.OnlyFavorites)
        {
            favorite = true;
        }

        if (selected is not null && !selected.SectionHeader)
        {
            switch (selected.Kind)
            {
                case NavNodeKind.Library:
                    libraryIds = [selected.LibraryId!];
                    break;
                case NavNodeKind.Folder:
                    libraryIds = [selected.LibraryId!];
                    folderPrefix = selected.FolderPath;
                    break;
                case NavNodeKind.Special when selected.FavoriteScope:
                    favorite = true;
                    break;
                case NavNodeKind.Category:
                    categoryId = selected.CategoryId;
                    break;
            }
        }

        return new AudioSearchQuery(
            Text: criteria.Text,
            LibraryIds: libraryIds,
            FolderPathPrefix: folderPrefix,
            TagNames: null,
            CategoryId: categoryId,
            Favorite: favorite,
            Formats: criteria.Formats,
            MinDurationMs: criteria.MinMs,
            MaxDurationMs: criteria.MaxMs,
            SampleRates: criteria.SampleRates,
            BitDepths: criteria.BitDepths,
            SortField: criteria.Field,
            Descending: criteria.Desc,
            PageSize: 100);
    }

    private async Task ReloadListAsync()
    {
        var query = BuildQuery();
        await List.LoadAsync(query);
        try
        {
            Search.ResultCount = await _host.Search.CountAsync(query, System.Threading.CancellationToken.None);
            Search.SetSynonymHint(query.Text);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "结果计数失败");
        }

        await RefreshFacetsAsync(query);

        // §11 空状态：无库引导 / 无结果引导
        int libraryCount;
        try
        {
            var libraries = await _host.LibraryService.ListLibrariesAsync();
            libraryCount = libraries.Count;
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取音效库列表失败");
            libraryCount = 0;
        }

        List.SetEmptyState(libraryCount > 0, queryActive: false);
    }

    private async Task RefreshFacetsAsync(AudioSearchQuery query)
    {
        try
        {
            var facets = await _host.Search.GetFacetsAsync(
                query with { SortField = AudioSortField.Name, Descending = false, PageSize = 1 },
                System.Threading.CancellationToken.None);
            Search.UpdateFacets(facets);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "筛选计数加载失败");
        }
    }

    private void OnNavSelection(object? sender, NavNode node)
    {
        if (!node.SectionHeader)
        {
            ScopeTitle = node.Name;
        }

        _ = ReloadListAsync();
    }

    private void OnShowDetailRequested(object? sender, AudioRowItem row)
    {
        Detail.SelectedTabIndex = 0;
        _ = Detail.LoadAsync(row.Id);
    }

    private void OnItemActivated(object? sender, AudioRowItem row)
        => _ = Player.AuditionAsync(row.Path, row.DisplayName);

    private void OnSelectedChanged(object? sender, AudioRowItem row)
        => _ = Detail.LoadAsync(row.Id);

    private void OnPlatformStateChanged(object? sender, ConnectionStateEx state)
    {
        Status.UpdatePlatformState(state);
        OnPropertyChanged(nameof(FocusSearchRequested));
    }

    private void OnPlatformNotice(object? sender, string notice) => Status.ShowPlatformNotice(notice);

    // ---- 扫描 ----
    private async void OnRescanRequested(object? sender, string libraryId)
    {
        await RunScanAsync(libraryId);
    }

    public async Task RunScanAsync(string libraryId)
    {
        if (Status.Scanning)
        {
            Status.Show("已有扫描任务在进行。");
            return;
        }

        var libraries = await _host.LibraryService.ListLibrariesAsync();
        var name = libraries.FirstOrDefault(l => l.Id == libraryId)?.Name ?? libraryId;

        _scanCts = new CancellationTokenSource();
        Status.StartScan(name);
        CancelScanCommand.RaiseCanExecuteChanged();

        var progress = new Progress<ScanProgress>(Status.UpdateScan);
        try
        {
            // 扫描必须在后台线程启动：LibraryScanner 在第一次真正异步 IO 前会同步枚举整棵目录树
            // （以及逐文件 FileInfo），大库/外接盘上会把 UI 线程占满，表现为“添加音效库后无响应”。
            // Task.Run 同时保证后续 await 的续体不再回到 Dispatcher。
            var report = await Task.Run(
                () => _host.Scanner.ScanAsync(new ScanOptions(libraryId), progress, _scanCts.Token),
                _scanCts.Token);
            Status.EndScan(report);
            foreach (var error in report.FileErrors.Take(5))
            {
                Status.Show($"扫描错误：{error.Path} — {error.Error}");
            }
        }
        catch (OperationCanceledException)
        {
            Status.CancelScan();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "扫描失败");
            Status.CancelScan();
        }
        finally
        {
            CancelScanCommand.RaiseCanExecuteChanged();
            try { await Nav.LoadAsync(); } catch (Exception ex) { AppReports.Report(ex, "刷新导航失败"); }
            await ReloadListAsync();
        }
    }

    private void CancelScan()
    {
        try { _scanCts.Cancel(); }
        catch { /* 已取消 */ }
    }

    // ---- 音效库 ----
    private void OnAddLibraryRequested(object? sender, EventArgs e) => OpenAddLibraryDialog();

    /// <summary>
    /// 从 Sound Cleaner 只读导入库/文件记录。使用后台线程 + 进度条，避免再次阻塞 UI。
    /// 不修改 Sound Cleaner 数据库，也不覆盖 WEN 中已存在的路径。
    /// </summary>
    private async Task ImportSoundCleanerAsync()
    {
        if (_importing || Status.Scanning)
        {
            Status.Show("已有扫描或导入任务在进行。");
            return;
        }

        var sourcePath = SoundCleanerLocator.FindDatabase();
        if (sourcePath is null)
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择 Sound Cleaner 数据库",
                Filter = "Sound Cleaner 数据库 (*.db)|*.db|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };
            if (picker.ShowDialog() != true)
            {
                return;
            }

            sourcePath = picker.FileName;
        }

        SoundCleanerPreview preview;
        try
        {
            preview = await Task.Run(
                () => _host.CleanerImporter.PreviewAsync(sourcePath, CancellationToken.None));
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取 Sound Cleaner 数据库失败");
            return;
        }

        if (preview.TotalFiles == 0)
        {
            Status.Show("Sound Cleaner 数据库里没有可导入的文件。");
            return;
        }

        var lines = preview.Libraries
            .Where(l => l.FileCount > 0)
            .Select(l =>
            {
                var target = l.TargetLibraryId is null ? "将新建库" : "已存在同根路径库，增量导入";
                return $"  • {l.Name}（{l.RootPath}）：{l.FileCount:N0} 个文件，{target}";
            });
        var message =
            $"检测到 Sound Cleaner 数据：\n\n{string.Join("\n", lines)}\n\n" +
            $"合计 {preview.TotalFiles:N0} 个文件。\n\n" +
            "导入只读取 Sound Cleaner 数据库，不会修改它；\n" +
            "文件记录会复制到当前 WEN 数据库，已存在的路径会自动跳过；\n" +
            "如果与已有库目录重叠，两个库会并列显示，不会合并或删除旧库；\n" +
            "不会移动或删除任何音频文件。\n\n" +
            "继续导入？";

        if (System.Windows.MessageBox.Show(
                message,
                "从 Sound Cleaner 导入",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        _importing = true;
        _scanCts = new CancellationTokenSource();
        Status.StartImport(preview.Libraries.Count(l => l.FileCount > 0));
        CancelScanCommand.RaiseCanExecuteChanged();

        var progress = new Progress<SoundCleanerImportProgress>(Status.UpdateImport);
        try
        {
            var report = await Task.Run(
                () => _host.CleanerImporter.ImportAsync(sourcePath, progress, _scanCts.Token),
                _scanCts.Token);

            Status.EndImport(report);
            if (report.Errors.Count > 0)
            {
                Status.Show($"导入完成，但有 {report.FilesFailed:N0} 个文件写入失败：{report.Errors[0]}");
            }
            else
            {
                Status.Show(
                    $"已从 Sound Cleaner 导入 {report.FilesImported:N0} 个文件，跳过 {report.FilesSkipped:N0} 个已存在文件。");
            }
        }
        catch (OperationCanceledException)
        {
            Status.CancelImport();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "Sound Cleaner 导入失败");
            Status.FailImport(ex.Message);
        }
        finally
        {
            _importing = false;
            CancelScanCommand.RaiseCanExecuteChanged();
            try { await Nav.LoadAsync(); } catch (Exception ex) { AppReports.Report(ex, "刷新导航失败"); }
            await ReloadListAsync();
        }
    }

    private void OpenAddLibraryDialog()
    {
        var vm = new AddLibraryDialogViewModel(_host);
        var dialog = new Views.Dialogs.AddLibraryDialog { DataContext = vm, Owner = System.Windows.Application.Current?.MainWindow };
        vm.Confirmed += (_, _) => dialog.DialogResult = true;
        dialog.ShowDialog();
        if (vm.Added is { } added)
        {
            // UI 3.0 修复：添加音效库后自动开始首次扫描。
            // 之前只刷新导航/列表，库是空的，用户会以为"加了库却没有任何音效"。
            Status.Show($"已添加音效库「{added.Name}」，正在扫描…");
            _ = RunScanAsync(added.Id);
        }
        else
        {
            _ = ReloadAllAsync();
        }
    }

    private void OnRemoveLibraryRequested(object? sender, string libraryId)
    {
        var confirm = System.Windows.MessageBox.Show(
            "移除仅取消该音效库与 WEN Sound Library 的关联，不会删除磁盘上的任何文件。确定移除？",
            "移除音效库",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _ = RemoveLibraryAsync(libraryId);
    }

    private async Task RemoveLibraryAsync(string libraryId)
    {
        var result = await _host.LibraryService.RemoveLibraryAsync(libraryId);
        if (result.IsSuccess)
        {
            Status.Show("音效库已移除（文件未删除）。");
        }
        else
        {
            Status.Show($"[{result.Error?.Code}] {result.Error?.Message}");
        }

        await ReloadAllAsync();
    }

    private async Task ReloadAllAsync()
    {
        await Nav.LoadAsync();
        await ReloadListAsync();
    }

    // ---- 批量编辑 / 重命名 / 任务中心 ----
    private IReadOnlyList<AudioRowItem> CurrentSelection()
        => List.SelectedItems.Count > 0 ? List.SelectedItems : List.SelectedOrEmpty().ToList();

    private void OpenBatchEditDialog()
    {
        var selection = CurrentSelection();
        if (selection.Count == 0)
        {
            Status.Show("请先选择要批量编辑的文件。");
            return;
        }

        var vm = new BatchEditDialogViewModel(_host, selection);
        var dialog = new Views.Dialogs.BatchEditDialog { DataContext = vm, Owner = System.Windows.Application.Current?.MainWindow };
        vm.Applied += (_, _) => dialog.DialogResult = true;
        dialog.ShowDialog();
        _ = ReloadListAsync();
    }

    private async void OpenRenameDialog()
    {
        var selection = CurrentSelection();
        if (selection.Count == 0)
        {
            Status.Show("请先选择要重命名的文件。");
            return;
        }

        var libraryId = Nav.SelectedNode?.LibraryId ?? await ResolveLibraryIdAsync(selection) ?? string.Empty;

        var inputs = selection.Select(r => new RenameInput(r.Id, r.FileName)).ToList();
        var vm = new RenameDialogViewModel(_host, libraryId ?? string.Empty, inputs);
        var dialog = new Views.Dialogs.RenameDialog { DataContext = vm, Owner = System.Windows.Application.Current?.MainWindow };
        vm.Applied += (_, _) => dialog.DialogResult = true;
        dialog.ShowDialog();
        _ = ReloadListAsync();
    }

    /// <summary>
    /// 打开“库整理与 UCS 命名”对话框：优先使用当前导航库；若当前在分类/全部文件，
    /// 则从选中文件反查所属库。没有可用库时不猜测，直接提示。
    /// </summary>
    private async void OpenOrganizeDialog()
    {
        var libraryId = Nav.SelectedNode?.LibraryId;
        if (string.IsNullOrWhiteSpace(libraryId))
        {
            var selection = CurrentSelection();
            if (selection.Count > 0)
            {
                libraryId = await ResolveLibraryIdAsync(selection);
            }
        }

        if (string.IsNullOrWhiteSpace(libraryId))
        {
            Status.Show("请先在左侧选择一个音效库（或选中该库中的文件）再打开库整理。");
            return;
        }

        var vm = new OrganizeDialogViewModel(_host, libraryId);
        var dialog = new Views.Dialogs.OrganizeDialog
        {
            DataContext = vm,
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
        await ReloadAllAsync();
    }

    /// <summary>
    /// 打开「AI 识别与一键分类」对话框（V5）：把主列表的当前选中项一起带进去，
    /// 这样用户可以先框选几条素材再“只识别所选”，不必每次都跑整库。
    /// </summary>
    private async void OpenAiClassifyDialog()
    {
        var selection = CurrentSelection();
        var libraryId = Nav.SelectedNode?.LibraryId;
        if (string.IsNullOrWhiteSpace(libraryId) && selection.Count > 0)
        {
            libraryId = await ResolveLibraryIdAsync(selection);
        }

        if (string.IsNullOrWhiteSpace(libraryId))
        {
            Status.Show("请先在左侧选择一个音效库（或选中该库中的文件）再打开 AI 识别。");
            return;
        }

        var vm = new AiClassifyDialogViewModel(_host, libraryId, selection.Select(r => r.Id).ToList());
        var dialog = new Views.Dialogs.AiClassifyDialog
        {
            DataContext = vm,
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
        await ReloadAllAsync();
    }

    private async Task<string?> ResolveLibraryIdAsync(IReadOnlyList<AudioRowItem> selection)
    {
        foreach (var row in selection)
        {
            var file = await _host.AudioFileRepo.GetByIdAsync(row.Id, System.Threading.CancellationToken.None);
            if (file is not null)
            {
                return file.LibraryId;
            }
        }

        return null;
    }

    /// <summary>
    /// 「⨍ 计算信息」（V7）：重新探测技术元数据（时长/采样率/声道/位深/码率/编码）并写回数据库。
    /// 作用范围：有勾选/选中 → 只算选中项；未选中且左侧选中了某个音效库 → 补算该库缺失项
    /// （上次探测失败或字段为空的记录，自愈语义）；两者都没有 → 提示先选择。
    /// 只读文件头，绝不修改音频文件本身；进度与取消复用扫描那条状态栏通道。
    /// </summary>
    private async void ComputeInfoAsync()
    {
        if (Status.Scanning)
        {
            Status.Show("已有扫描 / 计算任务在进行。");
            return;
        }

        var selection = CurrentSelection();
        var libraryId = Nav.SelectedNode?.LibraryId;
        var scopeLabel = string.Empty;

        _scanCts = new CancellationTokenSource();
        CancelScanCommand.RaiseCanExecuteChanged();

        var progress = new Progress<ProbeComputeProgress>(Status.UpdateCompute);
        ProbeComputeReport report;
        try
        {
            if (selection.Count > 0)
            {
                var ids = selection.Select(r => r.Id).ToList();
                scopeLabel = $"已选 {ids.Count:N0} 个文件";
                Status.StartCompute(ids.Count, scopeLabel);
                report = await Task.Run(
                    () => _host.ProbeCompute.ComputeByIdsAsync(ids, progress, _scanCts.Token),
                    _scanCts.Token);
            }
            else if (!string.IsNullOrWhiteSpace(libraryId))
            {
                var libraries = await _host.LibraryService.ListLibrariesAsync();
                scopeLabel = libraries.FirstOrDefault(l => l.Id == libraryId)?.Name ?? libraryId;
                Status.StartCompute(0, $"「{scopeLabel}」缺失项");
                report = await Task.Run(
                    () => _host.ProbeCompute.ComputeByLibraryAsync(libraryId, onlyMissing: true, progress, _scanCts.Token),
                    _scanCts.Token);
            }
            else
            {
                CancelScanCommand.RaiseCanExecuteChanged();
                Status.Show("请先勾选 / 选择文件，或在左侧选择一个音效库。");
                return;
            }
        }
        catch (OperationCanceledException)
        {
            Status.CancelCompute();
            return;
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "技术信息计算失败");
            Status.CancelCompute();
            return;
        }
        finally
        {
            CancelScanCommand.RaiseCanExecuteChanged();
        }

        Status.EndCompute(report);

        // 就地刷新已加载行（保留勾选与滚动位置）；只有“算选中项”才可能整表重载。
        List.ApplyProbeResults(report.Results);

        var summaryParts = new List<string> { $"技术信息计算完成：{scopeLabel}，成功 {report.Computed:N0}" };
        if (report.Failed > 0)
        {
            summaryParts.Add($"失败 {report.Failed:N0}");
        }

        if (report.Skipped > 0)
        {
            summaryParts.Add($"跳过非音频 {report.Skipped:N0}");
        }

        var summary = string.Join("，", summaryParts) + "。";
        if (report.Failed > 0 && report.Errors.Count > 0)
        {
            summary += $"失败首要原因：{report.Errors[0].Error}。";
        }

        if (report.Skipped > 0)
        {
            summary += "（跳过项多是旧版扫描误入库的非音频文件或 macOS 资源分叉，可用本报告底部的「清理垃圾索引…」" +
                       "或 菜单 →「清理非音频索引…」移除；不会删除磁盘文件）";
        }

        Status.Show(summary);

        // 有失败/跳过时单独开一张报告（非模态、不抢焦点），不打断继续操作。
        _lastProbeReport = report;
        ProbeReportCommand.RaiseCanExecuteChanged();
        if (report.Failed > 0 || report.Skipped > 0)
        {
            ShowProbeReport(activate: false);
        }
    }

    /// <summary>打开上一次计算报告（非模态；已有窗口则复用并前置）。</summary>
    private void ShowProbeReport(bool activate)
    {
        if (_lastProbeReport is null)
        {
            return;
        }

        if (_probeReportWindow is { IsLoaded: true })
        {
            if (activate)
            {
                _probeReportWindow.Activate();
            }

            return;
        }

        var window = new Views.Dialogs.ProbeReportWindow(_lastProbeReport, CleanUnsupportedCommand)
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        window.Closed += (_, _) => _probeReportWindow = null;
        _probeReportWindow = window;
        window.Show();
    }

    /// <summary>
    /// 清理旧版扫描误入库的非音频索引（.sfk/.txt/.url/.pdf 等）与 macOS 资源分叉（._xxx.wav）。
    /// 只删数据库索引，不动磁盘文件；先预览数量与样例，再二次确认。
    /// 范围跟随左侧选中的音效库；停在「全部文件」时清理全库。
    /// </summary>
    private async Task CleanUnsupportedAsync()
    {
        var libraryId = Nav.SelectedNode?.LibraryId;
        var scopeLabel = string.IsNullOrWhiteSpace(libraryId) ? "全部音效库" : $"「{Nav.SelectedNode?.Name}」";
        var scopePrefix = string.IsNullOrWhiteSpace(libraryId) ? "在全部音效库中" : $"在「{Nav.SelectedNode?.Name}」中";
        try
        {
            var stats = await _host.AudioFileRepo.CountUnsupportedAsync(libraryId, CancellationToken.None);
            if (stats.IsEmpty)
            {
                Status.Show("没有需要清理的垃圾索引——当前范围内所有记录都是受支持的音频格式。");
                return;
            }

            var preview = await _host.AudioFileRepo.PreviewUnsupportedAsync(libraryId, 8, CancellationToken.None);
            var sampleText = string.Join("\n", preview.Select(x => "  · " + x.Path));
            var confirm = System.Windows.MessageBox.Show(
                $"{scopePrefix}发现 {stats.ToSummary()}\n\n样例：\n{sampleText}\n\n" +
                "资源分叉是 macOS 拷盘时生成的 ._xxx 元数据文件；非音频扩展名则是旧版扫描误把 " +
                ".sfk（Sound Forge 波形缓存）、.hdp/.h2（Cubase 峰值）、.url/.txt/.pdf 等当成音频加入的。\n" +
                "清理只删除数据库索引，不会删除磁盘上的任何文件。\n\n是否继续？",
                "清理垃圾索引",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);
            if (confirm != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            Status.Show($"正在清理 {stats.Total:N0} 条垃圾索引…");
            var deleted = await _host.AudioFileRepo.DeleteUnsupportedAsync(libraryId, CancellationToken.None);

            // 报告里的「跳过」行已被删掉，旧报告再打开只会误导，直接失效。
            _lastProbeReport = null;
            ProbeReportCommand.RaiseCanExecuteChanged();

            await ReloadListAsync();
            await Nav.RefreshAsync();
            Status.Show($"已清理 {deleted:N0} 条垃圾索引（磁盘文件未被改动）。");
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "清理非音频索引失败");
            Status.Show($"清理失败：{ex.Message}");
        }
    }

    private void OpenTaskCenterDialog()
    {
        var selection = CurrentSelection();
        var vm = new TaskCenterDialogViewModel(
            _host,
            Nav.SelectedNode?.LibraryId ?? string.Empty,
            selection.Select(r => r.Id).ToList());
        var dialog = new Views.Dialogs.TaskCenterDialog { DataContext = vm, Owner = System.Windows.Application.Current?.MainWindow };
        _ = vm.RefreshAsync(); // 打开即刷新
        dialog.ShowDialog();
        _ = ReloadListAsync();
    }

    // ---- 设置 / 关于 ----
    private void OpenSettingsDialog() => ShowSettingsDialog(0);

    private void OpenAboutDialog() => ShowSettingsDialog(2);

    private void ShowSettingsDialog(int tabIndex)
    {
        var vm = new SettingsDialogViewModel(_host, Ui, tabIndex);
        var dialog = new Views.Dialogs.SettingsDialog
        {
            DataContext = vm,
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        dialog.ShowDialog();

        // 关闭后按最新偏好重排一次（例如刚把自动收起关掉）
        ApplyResponsiveLayout(System.Windows.Application.Current?.MainWindow?.ActualWidth ?? 1280);

        // 设置页里若做过索引清理，列表与左侧库计数都要重取，否则仍显示已删掉的记录。
        if (vm.IndexCleaned)
        {
            Status.Show("已清理非音频索引，正在刷新列表…");
            _ = RefreshAfterIndexCleanAsync();
        }
    }

    private async Task RefreshAfterIndexCleanAsync()
    {
        // 旧报告里的跳过行已被清掉，不作废会让「上次计算报告…」显示已不存在的记录。
        _lastProbeReport = null;
        ProbeReportCommand.RaiseCanExecuteChanged();
        await ReloadListAsync();
        await Nav.RefreshAsync();
        Status.Show("垃圾索引已清理（磁盘文件未被改动）。");
    }

    // ---- 备份 / 恢复 ----
    private async Task CreateBackupAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "创建备份",
            FileName = $"wen-sound-library-backup-{DateTime.Now:yyyyMMdd-HHmm}.db",
            DefaultExt = ".db",
            Filter = "备份文件 (*.db)|*.db",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var manifest = await _host.Backup.CreateBackupAsync(dialog.FileName, System.Threading.CancellationToken.None);
            Status.Show($"备份完成：{manifest.AudioFileCount} 个文件记录 → {dialog.FileName}");
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "创建备份失败");
            Status.Show($"创建备份失败：{ex.Message}");
        }
    }

    private async Task RestoreBackupAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "恢复备份",
            Filter = "备份文件 (*.db)|*.db",
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var verify = await _host.Backup.VerifyBackupAsync(dialog.FileName, System.Threading.CancellationToken.None);
            if (!verify.Valid)
            {
                Status.Show($"备份校验失败：{verify.Error}");
                return;
            }

            var confirm = System.Windows.MessageBox.Show(
                "恢复将用备份替换当前数据库（恢复前会自动保留一份 .pre-restore）。确定恢复？",
                "恢复备份",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            await _host.Backup.RestoreBackupAsync(dialog.FileName, System.Threading.CancellationToken.None);
            Status.Show("恢复完成，建议重启应用。");
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "恢复备份失败");
            Status.Show($"恢复备份失败：{ex.Message}");
        }
    }

    public void Dispose()
    {
    }
}
