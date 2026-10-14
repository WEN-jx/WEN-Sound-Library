using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.ViewModels;
using WENSoundLibrary.Core.Models;
using WENSoundLibrary.Core.Tags;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>批量编辑对话框 VM：标签（覆盖）/分类/收藏/描述/备注 + 影响数量预览 + 逐项成败汇总。</summary>
public sealed class BatchEditDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly IReadOnlyList<AudioRowItem> _selection;
    private string _tags = string.Empty;
    private string _category = string.Empty;
    private string _description = string.Empty;
    private string _notes = string.Empty;
    private bool _setFavorite = true;
    private bool _favoriteValue = true;
    private bool _applyTags;
    private bool _applyCategory;
    private bool _applyDescription;
    private bool _applyNotes;
    private string _resultText = string.Empty;

    public BatchEditDialogViewModel(AppHost host, IReadOnlyList<AudioRowItem> selection)
    {
        _host = host;
        _selection = selection;
        ExecuteCommand = new RelayCommand(ExecuteAsync, () => _selection.Count > 0);
    }

    public int AffectedCount => _selection.Count;

    public bool ApplyTags
    {
        get => _applyTags;
        set => SetProperty(ref _applyTags, value);
    }

    public string Tags
    {
        get => _tags;
        set => SetProperty(ref _tags, value);
    }

    public bool ApplyCategory
    {
        get => _applyCategory;
        set => SetProperty(ref _applyCategory, value);
    }

    public string Category
    {
        get => _category;
        set => SetProperty(ref _category, value);
    }

    public bool ApplyDescription
    {
        get => _applyDescription;
        set => SetProperty(ref _applyDescription, value);
    }

    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
    }

    public bool ApplyNotes
    {
        get => _applyNotes;
        set => SetProperty(ref _applyNotes, value);
    }

    public string Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value);
    }

    public bool SetFavorite
    {
        get => _setFavorite;
        set => SetProperty(ref _setFavorite, value);
    }

    public bool FavoriteValue
    {
        get => _favoriteValue;
        set => SetProperty(ref _favoriteValue, value);
    }

    public string ResultText
    {
        get => _resultText;
        private set => SetProperty(ref _resultText, value);
    }

    public RelayCommand ExecuteCommand { get; }

    public event EventHandler? Applied;

    private async Task ExecuteAsync()
    {
        var edits = new List<AudioFileFieldEdit>(_selection.Count);
        var categoryId = await ResolveCategoryIdAsync();

        foreach (var row in _selection)
        {
            edits.Add(new AudioFileFieldEdit(
                row.Id,
                DisplayName: null,
                CategoryId: ApplyCategory ? categoryId : null,
                Description: ApplyDescription ? (string.IsNullOrWhiteSpace(Description) ? null : Description.Trim()) : null,
                Notes: ApplyNotes ? (string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim()) : null,
                Favorite: SetFavorite ? FavoriteValue : null,
                Tags: ApplyTags ? ParseTags() : null));
        }

        BatchEditResult result;
        try
        {
            result = await _host.Metadata.BatchEditAsync(edits, System.Threading.CancellationToken.None);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "批量编辑失败");
            ResultText = $"批量编辑异常：{ex.Message}";
            return;
        }

        ResultText = result.Failures.Count == 0
            ? $"已完成：{result.Succeeded}/{result.Requested} 项成功。"
            : $"完成 {result.Succeeded}/{result.Requested} 项；失败 {result.Failures.Count} 项：" +
              string.Join("；", result.Failures.Take(5).Select(f => f.Error));
        Applied?.Invoke(this, EventArgs.Empty);
    }

    private List<TagInput> ParseTags()
    {
        return Tags
            .Split(',', '，', ';', '；')
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Select(t => new TagInput(t))
            .ToList();
    }

    private async Task<string?> ResolveCategoryIdAsync()
    {
        if (!ApplyCategory || string.IsNullOrWhiteSpace(Category))
        {
            return null;
        }

        var categories = await _host.Metadata.ListCategoriesAsync(System.Threading.CancellationToken.None);
        var existing = categories.FirstOrDefault(c =>
            string.Equals(c.Name, Category.Trim(), StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing.Id;
        }

        return await _host.Metadata.CreateCategoryAsync(Category.Trim(), null, null, System.Threading.CancellationToken.None);
    }
}
