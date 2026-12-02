using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.ViewModels;
using Brush = System.Windows.Media.Brush;
using CheckBox = System.Windows.Controls.CheckBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Control = System.Windows.Controls.Control;
using ListViewItem = System.Windows.Controls.ListViewItem;
using MenuItem = System.Windows.Controls.MenuItem;
namespace WENSoundLibrary.App.Views;

/// <summary>
/// FileListView 交互后端：虚拟化续页、选择同步、双击试听、右键定位、列头排序（含方向箭头）、
/// 列显示开关（设置窗口与列表内“列 ▾”共用同一份偏好）。
/// </summary>
public partial class FileListView
{
    public FileListView()
    {
        InitializeComponent();
        FileList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
        Loaded += OnLoaded;
        DataContextChanged += (_, _) => AttachViewModel(Vm);
    }

    private FileListViewModel? Vm => DataContext as FileListViewModel;

    /// <summary>列头点击排序请求（字段：name/duration/size；由 MainWindow 转 SearchPanel 处理）。</summary>
    public event EventHandler<string>? SortRequested;

    private GridViewColumnHeader? _activeSortHeader;

    // ---- 列显示开关 ----

    private bool _columnsAppliedFromSettings;

    private Dictionary<string, GridViewColumn> ColumnMap => _columnMap ??= new Dictionary<string, GridViewColumn>(StringComparer.OrdinalIgnoreCase)
    {
        ["category"] = ColCategory,
        ["duration"] = ColDuration,
        ["format"] = ColFormat,
        ["samplerate"] = ColSampleRate,
        ["channels"] = ColChannels,
        ["bitdepth"] = ColBitDepth,
        ["bitrate"] = ColBitrate,
        ["codec"] = ColCodec,
        ["size"] = ColSize,
        ["state"] = ColState,
        ["tags"] = ColTags,
    };

    private Dictionary<string, GridViewColumn>? _columnMap;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyColumnVisibility();
        StretchNameColumn();
        FileList.SizeChanged += (_, _) => StretchNameColumn();

        AttachViewModel(Vm);

        if (Vm?.Ui is { } ui && !_columnsAppliedFromSettings)
        {
            _columnsAppliedFromSettings = true;
            ui.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(UiSettings.HiddenColumns))
                {
                    ApplyColumnVisibility();
                    StretchNameColumn();
                }
            };
        }
    }

    private FileListViewModel? _attachedVm;

    /// <summary>订阅列表 VM 的“全选/全不选”请求（DataContext 变化时重挂）。</summary>
    private void AttachViewModel(FileListViewModel? vm)
    {
        if (ReferenceEquals(_attachedVm, vm))
        {
            return;
        }

        if (_attachedVm is not null)
        {
            _attachedVm.SelectAllRequested -= OnSelectAllRequested;
        }

        _attachedVm = vm;
        if (vm is not null)
        {
            vm.SelectAllRequested += OnSelectAllRequested;
        }
    }

    /// <summary>VM 请求全选/全不选：执行真正的 ListView 选择，SelectionChanged 会回同步勾选框。</summary>
    private void OnSelectAllRequested(object? sender, bool selectAll)
    {
        if (selectAll)
        {
            FileList.SelectAll();
        }
        else
        {
            FileList.UnselectAll();
        }
    }

    /// <summary>行首勾选框点击：只改这一行的选中状态（加法语义，不动其他已选行）。</summary>
    private void OnRowCheckClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || box.DataContext is not AudioRowItem row)
        {
            return;
        }

        if (FileList.ItemContainerGenerator.ContainerFromItem(row) is ListViewItem container)
        {
            container.IsSelected = box.IsChecked == true;
        }
    }

    /// <summary>表头全选框点击：未全选 → 全选；已全选 → 全不选（决策在 VM，动作在本视图）。</summary>
    private void OnHeaderCheckClick(object sender, RoutedEventArgs e) => Vm?.ToggleSelectAll();

    /// <summary>
    /// 让"显示名 / 文件名"列吸收多余宽度：窗口变宽时名称列变宽（不浪费空白），
    /// 窗口过窄时保留最小宽度，超出部分由横向滚动条承接（列不会永久看不到）。
    /// </summary>
    private void StretchNameColumn()
    {
        if (FileList.View is not GridView grid || !grid.Columns.Contains(ColName))
        {
            return;
        }

        double others = 0;
        foreach (var column in grid.Columns)
        {
            if (!ReferenceEquals(column, ColName))
            {
                others += column.ActualWidth;
            }
        }

        var viewport = FileList.VisualChild<ScrollViewer>()?.ViewportWidth ?? FileList.ActualWidth;
        if (viewport <= 0)
        {
            return;
        }

        const double MinNameWidth = 168;
        var target = Math.Max(MinNameWidth, viewport - others - 2);
        if (Math.Abs(ColName.Width - target) > 1)
        {
            ColName.Width = target;
        }
    }

    /// <summary>按当前偏好重建 GridView.Columns（主列始终在前）。</summary>
    private void ApplyColumnVisibility()
    {
        if (FileList.View is not GridView grid)
        {
            return;
        }

        var map = ColumnMap;
        var ordered = new List<GridViewColumn> { ColCheck, ColStar, ColName };
        foreach (var (key, _) in UiSettings.Columns)
        {
            var visible = Vm?.Ui?.IsColumnVisible(key) ?? true;
            if (visible && map.TryGetValue(key, out var column))
            {
                ordered.Add(column);
            }
        }

        // 已一致则不动，避免无谓的可视树重建
        if (grid.Columns.Count == ordered.Count)
        {
            var same = true;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (!ReferenceEquals(grid.Columns[i], ordered[i]))
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        for (var i = grid.Columns.Count - 1; i >= 0; i--)
        {
            grid.Columns.RemoveAt(i);
        }

        foreach (var column in ordered)
        {
            grid.Columns.Add(column);
        }

        Dispatcher.BeginInvoke(new Action(StretchNameColumn), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnColumnButtonClick(object sender, RoutedEventArgs e)
    {
        var ui = Vm?.Ui;
        if (ui is null)
        {
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = ColumnButton,
            Placement = PlacementMode.Bottom,
        };

        foreach (var (key, label) in UiSettings.Columns)
        {
            var item = new MenuItem
            {
                Header = label,
                IsCheckable = true,
                IsChecked = ui.IsColumnVisible(key),
                StaysOpenOnClick = true,
            };
            var capturedKey = key;
            item.Click += (_, _) => ui.SetColumnVisible(capturedKey, !ui.IsColumnVisible(capturedKey));
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var showAll = new MenuItem { Header = "显示全部列" };
        showAll.Click += (_, _) => ui.HiddenColumns = string.Empty;
        menu.Items.Add(showAll);

        menu.IsOpen = true;
    }

    // ---- 排序 ----

    private void OnSortByName(object sender, RoutedEventArgs e) => RequestSort(sender, "name");

    private void OnSortByDuration(object sender, RoutedEventArgs e) => RequestSort(sender, "duration");

    private void OnSortBySize(object sender, RoutedEventArgs e) => RequestSort(sender, "size");

    /// <summary>点击列头：高亮当前排序列（UI 2.0 §4），再转交排序请求（方向箭头由 MainWindow 回填）。</summary>
    private void RequestSort(object sender, string field)
    {
        if (_activeSortHeader is not null)
        {
            _activeSortHeader.ClearValue(Control.ForegroundProperty);
            _activeSortHeader.ClearValue(Control.FontWeightProperty);
        }

        if (sender is GridViewColumnHeader header)
        {
            header.Foreground = (Brush)FindResource("Accent");
            header.FontWeight = FontWeights.Bold;
            _activeSortHeader = header;
        }

        SortRequested?.Invoke(this, field);
    }

    private static readonly Dictionary<string, string> SortHeaderBases = new(StringComparer.Ordinal)
    {
        ["name"] = "显示名 / 文件名",
        ["duration"] = "时长",
        ["size"] = "体积",
    };

    /// <summary>
    /// 回填排序方向箭头（▲ 升序 / ▼ 降序）。field 为 name/duration/size，
    /// 其他排序字段（如修改时间）不落在可排序列头时传 null，此时只清除箭头。
    /// </summary>
    public void UpdateSortIndicator(string? field, bool descending)
    {
        foreach (var (key, baseText) in SortHeaderBases)
        {
            var column = key switch
            {
                "name" => ColName,
                "duration" => ColDuration,
                _ => ColSize,
            };

            column.Header = string.Equals(key, field, StringComparison.Ordinal)
                ? baseText + (descending ? " ▼" : " ▲")
                : baseText;
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeight <= 0)
        {
            return;
        }

        // 距底 2 屏内预取下一页（keyset 续页）
        if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - e.ViewportHeight * 2)
        {
            if (Vm is not null && Vm.LoadMoreCommand.CanExecute(null))
            {
                Vm.LoadMoreCommand.Execute(null);
            }
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Vm?.SyncSelection(FileList.SelectedItems.Cast<AudioRowItem>());
    }

    private void OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.SelectedItem is { } row)
        {
            Vm.AuditionCommand.Execute(row);
        }
    }

    // ---- 拖到 DAW / 资源管理器（V10）----

    private System.Windows.Point _dragOrigin;
    private bool _dragArmed;

    /// <summary>
    /// 记录按下位置，供 <see cref="OnPreviewMouseMove"/> 判断是否越过了系统拖拽阈值。
    /// 点在勾选框上时不武装拖拽——否则想勾选却会因为手抖把一整批文件拖出去。
    /// </summary>
    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragArmed = false;
        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        if (FindAncestor<CheckBox>(source) is not null ||
            FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) is not null)
        {
            return;
        }

        if (FindAncestor<ListViewItem>(source) is null)
        {
            return;
        }

        _dragOrigin = e.GetPosition(FileList);
        _dragArmed = true;
    }

    /// <summary>
    /// 把选中行以 FileDrop 拖出去：Premiere / Reaper / Audition / 资源管理器都能直接接收。
    /// 只给文件路径，不做自定义格式——兼容性最好，也不需要各 DAW 装插件。
    /// </summary>
    private void OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed || Vm is null)
        {
            return;
        }

        var now = e.GetPosition(FileList);
        if (Math.Abs(now.X - _dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(now.Y - _dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragArmed = false;

        var paths = Vm.SelectedOrEmpty()
            .Select(r => r.Path)
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        // WinForms 也定义了同名类型（本程序用 WinForms NotifyIcon 做托盘），必须全限定到 WPF 版本。
        var data = new System.Windows.DataObject();
        data.SetData(System.Windows.DataFormats.FileDrop, paths);
        // 纯文本兜底：拖到不支持文件拖放的输入框（聊天、笔记）时至少能黏出路径。
        data.SetData(System.Windows.DataFormats.UnicodeText, string.Join(Environment.NewLine, paths));

        try
        {
            DragDrop.DoDragDrop(FileList, data, System.Windows.DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            AppReports.Report(ex, "拖拽文件失败");
        }
    }

    private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 右键未选中行时先选中该行，保证菜单命令作用于正确目标
        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        var row = FindAncestor<ListViewItem>(source);
        if (row?.DataContext is AudioRowItem item && Vm is not null)
        {
            // 右键落在未选中行：按专业素材工具的习惯，先清空旧选择，只选这一行；
            // 右键落在已选中行：保留多选，命令作用于全部已选文件。
            if (!row.IsSelected)
            {
                FileList.UnselectAll();
                row.IsSelected = true;
            }

            Vm.SyncSelection(FileList.SelectedItems.Cast<AudioRowItem>());
            Vm.SelectedItem = item;
        }
    }

    private static T? FindAncestor<T>(DependencyObject current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
