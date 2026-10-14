using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.App.ViewModels;

public enum NavNodeKind
{
    Special,   // 全部文件 / 收藏
    Library,   // 音效库
    Folder,    // 文件夹树节点
}

/// <summary>导航树节点（库 / 文件夹 / 虚拟节点）。文件夹子级按需懒加载。</summary>
public sealed class NavNode : ObservableObject
{
    private readonly Func<NavNode, Task>? _expandLoader;
    private bool _isExpanded;
    private bool _isSelected;
    private string _stateText = string.Empty;
    private bool _stateWarning;

    public NavNode(
        string name,
        NavNodeKind kind,
        Func<NavNode, Task>? expandLoader = null,
        string? libraryId = null,
        string? folderPath = null,
        bool favoriteScope = false)
    {
        Name = name;
        Kind = kind;
        _expandLoader = expandLoader;
        LibraryId = libraryId;
        FolderPath = folderPath;
        FavoriteScope = favoriteScope;
    }

    public string Name { get; }
    public NavNodeKind Kind { get; }
    public string? LibraryId { get; }
    public string? FolderPath { get; }
    public bool FavoriteScope { get; }

    public ObservableCollectionX<NavNode> Children { get; } = new();

    public string StateText
    {
        get => _stateText;
        set => SetProperty(ref _stateText, value);
    }

    public bool StateWarning
    {
        get => _stateWarning;
        set => SetProperty(ref _stateWarning, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!SetProperty(ref _isExpanded, value))
            {
                return;
            }

            if (value && _expandLoader is not null && Children.Count == 0)
            {
                _ = _expandLoader(this); // 懒加载失败不阻塞 UI（异常上抛到同步上下文外，记日志）
            }
        }
    }

    /// <summary>树控件用的行文本（库节点附状态与计数）。</summary>
    public string Header => string.IsNullOrEmpty(StateText) ? Name : $"{Name}（{StateText}）";
}

/// <summary>轻量 ObservableCollection（带范围添加）。</summary>
public sealed class ObservableCollectionX<T> : System.Collections.ObjectModel.ObservableCollection<T>
{
    public void AddRange(IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
            System.Collections.Specialized.NotifyCollectionChangedAction.Add, new List<T>(items)));
    }
}

/// <summary>左侧导航：音效库树 + 收藏 + 全部文件。</summary>
public sealed class LibraryNavViewModel : ObservableObject
{
    private readonly AppHost _host;
    private NavNode? _selected;

    public LibraryNavViewModel(AppHost host)
    {
        _host = host;
        AddLibraryCommand = new RelayCommand(OpenAddLibrary);
        RemoveLibraryCommand = new RelayCommand(ConfirmRemoveSelected, () => _selected?.LibraryId is not null);
        RescanCommand = new RelayCommand(RescanSelected, () => _selected?.LibraryId is not null);
    }

    public ObservableCollectionX<NavNode> Nodes { get; } = new();

    public NavNode? SelectedNode
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value) || value is null)
            {
                return;
            }

            SelectionChanged?.Invoke(this, value);
            RemoveLibraryCommand.RaiseCanExecuteChanged();
            RescanCommand.RaiseCanExecuteChanged();
        }
    }

    public event EventHandler<NavNode>? SelectionChanged;

    /// <summary>请求扫描（由 MainViewModel 与状态栏协作执行）：参数为 libraryId。</summary>
    public event EventHandler<string>? RescanRequested;

    public RelayCommand AddLibraryCommand { get; }
    public RelayCommand RemoveLibraryCommand { get; }
    public RelayCommand RescanCommand { get; }

    /// <summary>构建虚拟节点 + 各库节点（含卷状态与文件数）。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        Nodes.Clear();
        Nodes.Add(new NavNode("全部文件", NavNodeKind.Special));
        Nodes.Add(new NavNode("收藏", NavNodeKind.Special, favoriteScope: true));

        var libraries = await _host.LibraryService.ListLibrariesAsync(ct);
        foreach (var library in libraries)
        {
            ct.ThrowIfCancellationRequested();
            var node = new NavNode(library.Name, NavNodeKind.Library, LoadFolderChildrenAsync, library.Id);
            await RefreshLibraryNodeAsync(node, library, ct);
            Nodes.Add(node);
        }
    }

    private async Task RefreshLibraryNodeAsync(NavNode node, SoundLibrary library, CancellationToken ct)
    {
        try
        {
            var status = await _host.LibraryService.GetVolumeStatusAsync(library.Id, ct);
            var count = await _host.AudioFileRepo.CountByLibraryAsync(library.Id, ct);
            var online = status.IsSuccess && status.Value?.VolumeOnline == true;
            node.StateText = online ? $"{count} 项" : "卷离线";
            node.StateWarning = !online;
        }
        catch (Exception ex)
        {
            node.StateText = "状态未知";
            node.StateWarning = true;
            AppReports.Report(ex, "读取音效库状态失败");
        }
    }

    private async Task LoadFolderChildrenAsync(NavNode node)
    {
        if (node.LibraryId is null)
        {
            return;
        }

        try
        {
            var folders = await _host.FolderRepo.GetChildrenAsync(node.LibraryId, node.FolderPath, CancellationToken.None);
            node.Children.Clear();
            foreach (var folder in folders)
            {
                node.Children.Add(new NavNode(
                    folder.Name,
                    NavNodeKind.Folder,
                    LoadFolderChildrenAsync,
                    node.LibraryId,
                    folder.Path)
                {
                    StateText = folder.FileCount > 0 ? $"{folder.FileCount}" : string.Empty,
                });
            }
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "读取文件夹列表失败");
        }
    }

    private void OpenAddLibrary()
    {
        AddLibraryRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? AddLibraryRequested;

    private void ConfirmRemoveSelected()
    {
        if (_selected?.LibraryId is null)
        {
            return;
        }

        RemoveLibraryRequested?.Invoke(this, _selected.LibraryId);
    }

    public event EventHandler<string>? RemoveLibraryRequested;

    private void RescanSelected()
    {
        if (_selected?.LibraryId is null)
        {
            return;
        }

        RemoveLibraryCommand.RaiseCanExecuteChanged();
        RescanRequested?.Invoke(this, _selected.LibraryId);
    }

    /// <summary>移除库后刷新（无则不崩）。</summary>
    public async Task RefreshAsync(CancellationToken ct = default) => await LoadAsync(ct);
}
