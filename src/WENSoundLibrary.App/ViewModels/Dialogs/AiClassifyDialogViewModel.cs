using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Ai;
using WENSoundLibrary.Core.Organize;

namespace WENSoundLibrary.App.ViewModels.Dialogs;


/// <summary>AI 命名预览行。</summary>
public sealed class AiNamingRow : ObservableObject
{
    private bool _isSelected;

    public AiNamingRow(NamingFileRow row)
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

    public bool HasAi => Row.HasAi;

    public string AiLabel => Row.HasAi
        ? string.Equals(Row.AiLabelEn, Row.AiLabelZh, StringComparison.Ordinal)
            ? Row.AiLabelEn!
            : $"{Row.AiLabelZh}（{Row.AiLabelEn}）"
        : "—";

    public string ScoreText => Row.HasAi ? $"{Row.AiScore * 100:F0}%" : "—";

    public string CategoryLabel => Row.CategoryLabel;

    /// <summary>原分类（未分类 / 具体分类名）——与 AI 建议分类分列显示，不叠加。</summary>
    public string ExistingCategoryLabel => Row.ExistingCategoryLabel;

    /// <summary>来源：保留原名 / AI 识别 / 路径推断。</summary>
    public string SourceLabel => Row.SourceLabel;

    /// <summary>该行是否被「名称优先」保留（不识别、不改名）。</summary>
    public bool IsPreserved => Row.IsPreserved;

    /// <summary>一级分类：环境声 / 音效 / 人声 / 动物 / 音乐 / 机械与交通。</summary>
    public string FamilyLabel => Row.AiFamilyLabel;

    /// <summary>二级分类：UCS 大类 · 子类（例如 水 · 水流）。</summary>
    public string PathLabel => Row.AiPathLabelText;

    /// <summary>UCS CatID（官方表可用时形如 WATRFlow）。</summary>
    public string CatIdLabel => string.IsNullOrWhiteSpace(Row.AiCatId) ? "—" : Row.AiCatId!;

    public string OldName => Row.OldName;

    public string NewName => Row.NewFileName;

    public string Status => !string.IsNullOrEmpty(Row.ConflictReason)
        ? Row.ConflictReason
        : Row.NeedsChange ? "待改名" : "已符合";

    public bool CanSelect => Row.IsSelected;
}

/// <summary>
/// AI 识别与一键分类/重命名对话框 VM（V4）：
/// 1) YAMNet ONNX 识别当前库全部文件（离线 CPU）；
/// 2) AudioSet 标签 → UCS 分类 + 统一命名预览；
/// 3) 用户确认后写分类 / AI 标签 / 可选物理重命名（可回退）。
/// </summary>
public sealed class AiClassifyDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly string? _initialLibraryId;
    private readonly IReadOnlyList<string> _initialSelectionIds;
    private OrganizeLibraryOption? _selectedLibrary;
    private LibraryAnalysis? _analysis;
    private bool _isBusy;
    private bool _applyCategories = true;
    private bool _applyNaming = true;
    private bool _changePhysicalFile;
    private bool _applyTags = true;
    private string _minScoreText = "0.25";
    private string _creatorIdText = "WEN";
    private bool _useAiLabelAsDescription = true;
    private bool _preserveNamedFiles = true;
    private string _summaryText = "选择音效库后点击“AI 识别”。";
    private string _statusText = string.Empty;
    private string _conflictText = string.Empty;

    public AiClassifyDialogViewModel(AppHost host, string? initialLibraryId, IReadOnlyList<string>? initialSelectionIds = null)
    {
        _host = host;
        _initialLibraryId = initialLibraryId;
        _initialSelectionIds = initialSelectionIds ?? [];
        ClassifyCommand = new RelayCommand(() => ClassifyAsync(null), () => SelectedLibrary is not null && !IsBusy);
        ClassifySelectedCommand = new RelayCommand(
            () => ClassifyAsync(SelectedFileIds()),
            () => SelectedLibrary is not null && !IsBusy && HasInitialSelection);
        ApplyCommand = new RelayCommand(ApplyAsync, () => _analysis is not null && !IsBusy);
        SelectAllCommand = new RelayCommand(() => SetAllSelected(true), () => Rows.Count > 0 && !IsBusy);
        SelectNoneCommand = new RelayCommand(() => SetAllSelected(false), () => Rows.Count > 0 && !IsBusy);
        // V10：模型可换，这里显示当前实际使用的模型，避免"以为换了其实没换"。
        var model = _host.AiClassifier.Current;
        EngineText = _host.AiOrganizer.Classifier.IsAvailable
            ? $"引擎就绪：{model.Name}（AudioSet {model.ClassCount} 类）+ UCS {UcsOfficialCatalog.Version} 官方分类表（{UcsOfficialCatalog.Count} 个子类），全部离线 CPU 推理"
            : $"引擎不可用：{_host.AiOrganizer.Classifier.UnavailableReason}";
        if (!UcsOfficialCatalog.IsAvailable)
        {
            EngineText += $"；UCS 官方分类表未加载（{UcsOfficialCatalog.LoadError}），已降级为内置分类。";
        }
    }

    /// <summary>打开对话框时主列表里已选中的文件（用于“识别所选”）。</summary>
    public bool HasInitialSelection => _initialSelectionIds.Count > 0;

    public string ClassifySelectedText => HasInitialSelection
        ? $"AI 识别所选（{_initialSelectionIds.Count}）"
        : "AI 识别所选";

    private IReadOnlySet<string>? SelectedFileIds()
        => _initialSelectionIds.Count == 0 ? null : _initialSelectionIds.ToHashSet(StringComparer.Ordinal);

    public ObservableCollectionX<OrganizeLibraryOption> Libraries { get; } = new();
    public ObservableCollectionX<AiNamingRow> Rows { get; } = new();

    public string EngineText { get; }

    public OrganizeLibraryOption? SelectedLibrary
    {
        get => _selectedLibrary;
        set
        {
            if (SetProperty(ref _selectedLibrary, value))
            {
                ClassifyCommand.RaiseCanExecuteChanged();
                ClassifySelectedCommand.RaiseCanExecuteChanged();
                if (value is not null)
                {
                    // 打开对话框时主列表已选中文件 → 只识别所选；否则识别整库（沿用 V4 行为）。
                    _ = ClassifyAsync(SelectedFileIds());
                }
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
                ClassifyCommand.RaiseCanExecuteChanged();
                ClassifySelectedCommand.RaiseCanExecuteChanged();
                ApplyCommand.RaiseCanExecuteChanged();
                SelectAllCommand.RaiseCanExecuteChanged();
                SelectNoneCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>最低置信度阈值（0..1），低于该值的标签丢弃。</summary>
    public string MinScoreText
    {
        get => _minScoreText;
        set => SetProperty(ref _minScoreText, value);
    }

    /// <summary>UCS 四段式的 CreatorID（署名段）。</summary>
    public string CreatorIdText
    {
        get => _creatorIdText;
        set => SetProperty(ref _creatorIdText, value);
    }

    /// <summary>true=新文件名描述用 AI 标签（统一格式）；false=沿用原文件名描述。</summary>
    public bool UseAiLabelAsDescription
    {
        get => _useAiLabelAsDescription;
        set => SetProperty(ref _useAiLabelAsDescription, value);
    }

    /// <summary>
    /// true（默认）= 文件名已有明确语义时保留原名与原分类，只识别 1234.wav 这类通用名；
    /// false = 全部重新识别（旧行为）。
    /// </summary>
    public bool PreserveNamedFiles
    {
        get => _preserveNamedFiles;
        set => SetProperty(ref _preserveNamedFiles, value);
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

    public bool ApplyTags
    {
        get => _applyTags;
        set => SetProperty(ref _applyTags, value);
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

    public RelayCommand ClassifyCommand { get; }
    public RelayCommand ClassifySelectedCommand { get; }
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

    private AiClassifyOptions BuildOptions()
    {
        var minScore = 0.25f;
        if (float.TryParse(MinScoreText, out var parsed))
        {
            minScore = Math.Clamp(parsed, 0.01f, 0.99f);
        }

        var creatorId = string.IsNullOrWhiteSpace(CreatorIdText) ? UcsNaming.DefaultCreatorId : CreatorIdText.Trim();
        return new AiClassifyOptions(minScore, 3, UseAiLabelAsDescription, creatorId, PreserveNamedFiles);
    }

    private async Task ClassifyAsync(IReadOnlySet<string>? audioFileIds)
    {
        if (SelectedLibrary is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusText = "正在 AI 识别…";
        try
        {
            var progress = new Progress<AiProgress>(p =>
            {
                StatusText = $"AI 识别中 {p.Done}/{p.Total}：{p.CurrentName}";
            });
            _analysis = await _host.AiOrganizer.AnalyzeAsync(
                SelectedLibrary.Id, BuildOptions(), progress, CancellationToken.None, audioFileIds);

            Rows.Clear();
            foreach (var row in _analysis.Files)
            {
                Rows.Add(new AiNamingRow(row));
            }

            SummaryText = _analysis.Summary;
            var conflictCount = _analysis.Files.Count(r => !string.IsNullOrEmpty(r.ConflictReason));
            ConflictText = conflictCount == 0
                ? "命名预览无冲突。"
                : $"{conflictCount} 个文件有冲突/失败（默认不勾选，执行时跳过）。";
            StatusText = string.Empty;
            ApplyCommand.RaiseCanExecuteChanged();
            SelectAllCommand.RaiseCanExecuteChanged();
            SelectNoneCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "AI 识别失败");
            SummaryText = "AI 识别失败。";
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
                ApplyLibraryName: false,
                NewLibraryName: null);
            var result = await _host.AiOrganizer.ApplyAsync(_analysis, options, selectedIds, CancellationToken.None);
            StatusText = result.Summary + (result.Errors.Count == 0
                ? string.Empty
                : " " + string.Join("；", result.Errors.Take(5)));
            if (result.Organize.Categorized > 0 || result.Organize.Renamed > 0 || result.Tagged > 0)
            {
                Applied?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "AI 识别写入失败");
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
