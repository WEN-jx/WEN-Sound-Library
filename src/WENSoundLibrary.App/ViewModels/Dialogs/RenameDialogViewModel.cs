using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Rename;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>批量重命名预览行。</summary>
public sealed class RenamePreviewRow : ObservableObject
{
    public RenamePreviewRow(RenamePlanItem item)
    {
        Item = item;
        Conflict = item.HasConflict ? item.ConflictReason ?? "冲突" : string.Empty;
    }

    public RenamePlanItem Item { get; }

    public string OldFileName => Item.OldFileName;
    public string NewFileName => Item.NewFileName;
    public bool IsPhysical => Item.IsPhysical;
    public string Conflict { get; }
}

/// <summary>批量重命名对话框 VM：规则输入 + 令牌说明 + 预览表（冲突标红）+ 确认执行 + 回退。</summary>
public sealed class RenameDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly string _libraryId;
    private readonly IReadOnlyList<RenameInput> _inputs;
    private RenamePreview? _preview;
    private string _resultText = string.Empty;
    private bool _executed;

    public RenameDialogViewModel(AppHost host, string libraryId, IReadOnlyList<RenameInput> inputs)
    {
        _host = host;
        _libraryId = libraryId;
        _inputs = inputs;
        Pattern = "{index}-{name}";
        StartIndex = 1;
        IndexPadding = 2;
        LowerCaseExtension = true;
        PreviewCommand = new RelayCommand(BuildPreview);
        ExecuteCommand = new RelayCommand(ExecuteAsync, () => _preview is { Items.Count: > 0 });
        UndoCommand = new RelayCommand(UndoAsync, () => _executed);
    }

    public const string TokenHelp =
        "可用令牌：{name}=原文件名（不含扩展名）  {index}=序号  {date}=日期  {ext}=扩展名\n" +
        "示例：{date}-{index}-{name}.{ext}\n" +
        "默认仅修改显示名；勾选“物理重命名”会真正改动磁盘文件名（谨慎）。";

    public string Pattern { get; set; } = "{index}-{name}";
    public int StartIndex { get; set; } = 1;
    public int IndexPadding { get; set; } = 2;
    public string DateFormat { get; set; } = "yyyyMMdd";
    public bool LowerCaseExtension { get; set; } = true;
    public bool ChangePhysicalFile { get; set; }

    public ObservableCollectionX<RenamePreviewRow> Rows { get; } = new();

    public string ConflictsText { get; private set; } = string.Empty;
    public string WarningsText { get; private set; } = string.Empty;

    public string ResultText
    {
        get => _resultText;
        private set => SetProperty(ref _resultText, value);
    }

    public RelayCommand PreviewCommand { get; }
    public RelayCommand ExecuteCommand { get; }
    public RelayCommand UndoCommand { get; }

    public event EventHandler? Applied;

    private void BuildPreview()
    {
        var rule = new RenameRule(
            Pattern,
            StartIndex,
            IndexPadding,
            string.IsNullOrWhiteSpace(DateFormat) ? null : DateFormat,
            LowerCaseExtension,
            ChangePhysicalFile);

        try
        {
            _preview = _host.Rename.Preview(_inputs, rule);
            Rows.Clear();
            foreach (var item in _preview.Items)
            {
                Rows.Add(new RenamePreviewRow(item));
            }

            ConflictsText = _preview.Conflicts.Count > 0
                ? $"冲突 {_preview.Conflicts.Count} 项：" + string.Join("；", _preview.Conflicts.Take(5))
                : "无冲突";
            OnPropertyChanged(nameof(ConflictsText));
            WarningsText = _preview.Warnings.Count > 0
                ? string.Join("；", _preview.Warnings.Take(5))
                : string.Empty;
            OnPropertyChanged(nameof(WarningsText));
            ResultText = string.Empty;
            ExecuteCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "生成重命名预览失败");
            ResultText = $"预览失败：{ex.Message}";
        }
    }

    private async Task ExecuteAsync()
    {
        if (_preview is null)
        {
            return;
        }

        if (ChangePhysicalFile)
        {
            var confirmation = System.Windows.MessageBox.Show(
                $"即将实际重命名磁盘上的 {_preview.Items.Count(item => !item.HasConflict)} 个文件。此操作会改变外部项目对原路径的引用；若失败需通过操作历史恢复。是否确认执行？",
                "确认物理文件重命名",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);
            if (confirmation != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }
        }

        var plan = new RenamePlan(
            BatchId: Guid.NewGuid().ToString("N"),
            LibraryId: _libraryId,
            ChangePhysicalFile: ChangePhysicalFile,
            Pattern: Pattern,
            Items: _preview.Items,
            ConfirmedBy: "user");

        try
        {
            var outcome = await _host.Rename.ExecuteAsync(plan, System.Threading.CancellationToken.None);
            _executed = true;
            UndoCommand.RaiseCanExecuteChanged();
            _lastBatchId = plan.BatchId;
            ResultText = outcome.Failed == 0
                ? $"已重命名 {outcome.Succeeded} 项。"
                : $"重命名完成：成功 {outcome.Succeeded}，失败 {outcome.Failed}：" +
                  string.Join("；", outcome.Failures.Take(5).Select(f => f.Error));
            Applied?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "执行重命名失败");
            ResultText = $"执行失败：{ex.Message}";
        }
    }

    private string? _lastBatchId;

    private async Task UndoAsync()
    {
        if (_lastBatchId is null)
        {
            return;
        }

        try
        {
            var outcome = await _host.Rename.UndoBatchAsync(_lastBatchId, System.Threading.CancellationToken.None);
            ResultText = outcome.Failed == 0
                ? $"已回退 {outcome.Succeeded} 项。"
                : $"回退完成：成功 {outcome.Succeeded}，失败 {outcome.Failed}：" +
                  string.Join("；", outcome.Failures.Take(5).Select(f => f.Error));
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "回退重命名失败");
            ResultText = $"回退失败：{ex.Message}";
        }
    }
}
