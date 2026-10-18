using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WENSoundLibrary.App.ViewModels;
namespace WENSoundLibrary.App.Views;

/// <summary>FileListView 交互后端：虚拟化续页、选择同步、双击试听、右键定位、列头排序。</summary>
public partial class FileListView
{
    public FileListView()
    {
        InitializeComponent();
        FileList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    private FileListViewModel? Vm => DataContext as FileListViewModel;

    /// <summary>列头点击排序请求（字段：name/duration/size；由 MainWindow 转 SearchPanel 处理）。</summary>
    public event EventHandler<string>? SortRequested;

    private System.Windows.Controls.GridViewColumnHeader? _activeSortHeader;

    private void OnSortByName(object sender, RoutedEventArgs e) => RequestSort(sender, "name");

    private void OnSortByDuration(object sender, RoutedEventArgs e) => RequestSort(sender, "duration");

    private void OnSortBySize(object sender, RoutedEventArgs e) => RequestSort(sender, "size");

    /// <summary>点击列头：高亮当前排序列（UI 2.0 §4 排序可视反馈），再转交排序请求。</summary>
    private void RequestSort(object sender, string field)
    {
        if (_activeSortHeader is not null)
        {
            _activeSortHeader.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            _activeSortHeader.ClearValue(System.Windows.Controls.Control.FontWeightProperty);
        }

        if (sender is System.Windows.Controls.GridViewColumnHeader header)
        {
            header.Foreground = (System.Windows.Media.Brush)FindResource("Accent");
            header.FontWeight = FontWeights.Bold;
            _activeSortHeader = header;
        }

        SortRequested?.Invoke(this, field);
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

    private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 右键未选中行时先选中该行，保证菜单命令作用于正确目标
        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        var row = FindAncestor<System.Windows.Controls.ListViewItem>(source);
        if (row?.DataContext is AudioRowItem item && Vm is not null)
        {
            row.IsSelected = true;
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
