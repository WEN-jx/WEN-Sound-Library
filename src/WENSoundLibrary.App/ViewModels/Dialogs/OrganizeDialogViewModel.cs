using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Organize;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>库整理对话框里的音效库选项。</summary>
public sealed record OrganizeLibraryOption(string Id, string Name, string RootPath);

/// <summary>相似文件夹分组行（只读建议）。</summary>
public sealed class FolderGroupRow
{
    public FolderGroupRow(FolderGroup group)
    {
        Group = group;
    }

    public FolderGroup Group { get; }
    public string SuggestedName => Group.SuggestedName;
    public string CategoryLabel => Group.CategoryLabel;
    public int FileCount => Group.FileCount;
    public int FolderCount => Group.FolderCount;
    public string SimilarText => Group.IsSimilar ? "相似" : "独立";
    public string Reason => Group.Reason;
    public string Paths => Group.FolderPaths;
}

/// <summary>命名预览行（复选框可选，冲突行默认不选）。</summary>
public sealed class OrganizeNamingRow : ObservableObject
{
    private bool _isSelected;

    public OrganizeNamingRow(NamingFileRow row)
    {
        Row = row;
        _isSelected = row.IsSelected;
    }

    public NamingFileRow Row { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string OldName => Row.OldName;
    public string NewName => Row.NewFileName;
    public string FolderLabel => Row.FolderLabel;
    public string CategoryLabel => Row.CategoryLabel;
    public string Conflict => Row.ConflictReason ?? string.Empty;
    public bool CanSelect => Row.IsSelected;
    public string Status => !string.IsNullOrEmpty(Row.ConflictReason)
        ? Row.ConflictReason
        : Row.NeedsChange ? "待改名" : "已符合";
}

/// <summary>
/// 库整理对话框 VM：
/// 1) 选择音效库 → 扫描 folders/audio_files 投影；
/// 2) 显示相似/同名文件夹分组与建议分类；
/// 3) 预览 UCS 风格文件名（零副作用）；
/// 4) 用户确认后写分类/显示名/可选物理文件名，并可选更新库名。
/// </summary>
public sealed class OrganizeDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly string? _initialLibraryId;
    private OrganizeLibraryOption? _selectedLibrary;
    private LibraryAnalysis? _analysis;
    private bool _isBusy;
    private string _newLibraryName = string.Empty;
    private bool _applyLibraryName = true;
    private bool _applyCategories = true;
    private bool _applyNaming = true;
    private bool _changePhysicalFile;
    private string _summaryText = "选择音效库后点击“扫描分析”。";
    private string _statusText = string.Empty;
    private string _conflictText = string.Empty;

    public OrganizeDialogViewModel(AppHost host, string? initialLibraryId)
    {
        _host = host;
        _initialLibraryId = initialLibraryId;
        AnalyzeCommand = new RelayCommand(AnalyzeAsync, () => SelectedLibrary is not null && !IsBusy);
        ApplyCommand = new RelayCommand(ApplyAsync, () => _analysis is not null && !IsBusy);
        SelectAllCommand = new RelayCommand(() => SetAllSelected(true), () => Rows.Count > 0 && !IsBusy);
        SelectNoneCommand = new RelayCommand(() => SetAllSelected(false), () => Rows.Count > 0 && !IsBusy);
    }

    public ObservableCollectionX<OrganizeLibraryOption> Libraries { get; } = new();
    public ObservableCollectionX<FolderGroupRow> FolderGroups { get; } = new();
    public ObservableCollectionX<OrganizeNamingRow> Rows { get; } = new();

    public OrganizeLibraryOption? SelectedLibrary
    {
        get => _selectedLibrary;
        set
        {
            if (SetProperty(ref _selectedLibrary, value))
            {
                AnalyzeCommand.RaiseCanExecuteChanged();
                _ = AnalyzeAsync();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                AnalyzeCommand.RaiseCanExecuteChanged();
                ApplyCommand.RaiseCanExecuteChanged();
                SelectAllCommand.RaiseCanExecuteChanged();
                SelectNoneCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewLibraryName
    {
        get => _newLibraryName;
        set => SetProperty(ref _newLibraryName, value);
    }

    public bool ApplyLibraryName
    {
        get => _applyLibraryName;
        set => SetProperty(ref _applyLibraryName, value);
    }

    public bool ApplyCategories
    {
        get => _applyCategories;
        set => SetProperty(ref _applyCategories, value);
    }

    public bool ApplyNaming
    {
        get => _applyNaming;
        set => SetProperty(ref _applyNaming, value);
    }

    public bool ChangePhysicalFile
    {
        get => _changePhysicalFile;
        set
        {
            if (SetProperty(ref _changePhysicalFile, value) && value)
            {
                StatusText = "物理重命名会真正改动磁盘文件名；不会移动文件夹，也不会跨目录移动素材。";
            }
        }
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ConflictText
    {
        get => _conflictText;
        private set => SetProperty(ref _conflictText, value);
    }

    public RelayCommand AnalyzeCommand { get; }
    public RelayCommand ApplyCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }

    public event EventHandler? Applied;

    public async Task InitializeAsync()
    {
        try
        {
            var libraries = await _host.LibraryService.ListLibrariesAsync();
            foreach (var library in libraries)
            {
                Libraries.Add(new OrganizeLibraryOption(library.Id, library.Name, library.RootPath));
            }

            SelectedLibrary = Libraries.FirstOrDefault(l => l.Id == _initialLibraryId) ?? Libraries.FirstOrDefault();
            if (Libraries.Count == 0)
            {
                SummaryText = "当前没有音效库，请先在主界面添加音效库。";
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取音效库列表失败");
            SummaryText = $"读取音效库失败：{ex.Message}";
        }
    }

    private async Task AnalyzeAsync()
    {
        if (SelectedLibrary is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusText = "正在扫描文件夹与文件名…";
        try
        {
            _analysis = await _host.Organizer.AnalyzeAsync(SelectedLibrary.Id, CancellationToken.None);
            FolderGroups.Clear();
            foreach (var group in _analysis.FolderGroups)
            {
                FolderGroups.Add(new FolderGroupRow(group));
            }

            Rows.Clear();
            foreach (var row in _analysis.Files)
            {
                Rows.Add(new OrganizeNamingRow(row));
            }

            NewLibraryName = _analysis.SuggestedLibraryName;
            SummaryText = _analysis.Summary;
            var conflictCount = _analysis.Files.Count(r => !string.IsNullOrEmpty(r.ConflictReason));
            ConflictText = conflictCount == 0
                ? "命名预览无冲突。"
                : $"{conflictCount} 个文件有冲突（默认不勾选，执行时跳过）。";
            StatusText = string.Empty;
            ApplyCommand.RaiseCanExecuteChanged();
            SelectAllCommand.RaiseCanExecuteChanged();
            SelectNoneCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "库整理分析失败");
            SummaryText = "分析失败。";
            StatusText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (_analysis is null || IsBusy)
        {
            return;
        }

        var selectedIds = Rows.Where(r => r.IsSelected).Select(r => r.Row.AudioFileId).ToHashSet(StringComparer.Ordinal);
        if (selectedIds.Count == 0)
        {
            StatusText = "没有选中任何文件。";
            return;
        }

        if (ChangePhysicalFile)
        {
            var confirm = System.Windows.MessageBox.Show(
                $"即将真正重命名磁盘上的音频文件（{selectedIds.Count} 个候选中仅处理需要改名的文件）。\n\n" +
                "不会移动文件夹，也不会跨目录移动素材；但仍会改变外部项目对原文件路径的引用。\n" +
                "可通过本次操作历史回退。是否继续？",
                "确认物理重命名",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);
            if (confirm != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }
        }

        IsBusy = true;
        StatusText = "正在写入…";
        try
        {
            var options = new OrganizeApplyOptions(
                ApplyNaming,
                ChangePhysicalFile,
                ApplyCategories,
                ApplyLibraryName,
                NewLibraryName);
            var result = await _host.Organizer.ApplyAsync(
                _analysis, options, selectedIds, CancellationToken.None);
            StatusText = result.Summary + (result.Errors.Count == 0
                ? string.Empty
                : " " + string.Join("；", result.Errors.Take(5)));
            if (result.Categorized > 0 || result.Renamed > 0 || result.LibraryRenamed)
            {
                Applied?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "库整理写入失败");
            StatusText = $"写入失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetAllSelected(bool selected)
    {
        foreach (var row in Rows)
        {
            row.IsSelected = selected && row.CanSelect;
        }
    }
}
