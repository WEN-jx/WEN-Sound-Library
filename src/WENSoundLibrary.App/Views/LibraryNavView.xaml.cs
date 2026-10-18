using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WENSoundLibrary.App.ViewModels;

namespace WENSoundLibrary.App.Views;

/// <summary>LibraryNavView 交互后端：树选择同步 + 懒加载异常兜底。</summary>
public partial class LibraryNavView
{
    public LibraryNavView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is LibraryNavViewModel vm)
            {
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(LibraryNavViewModel.SelectedNode) && vm.SelectedNode is { } node)
                    {
                        SelectNode(node);
                    }
                };
            }
        };
    }

    private void SelectNode(NavNode target)
    {
        foreach (var item in NavTree.Items)
        {
            if (item is NavNode node && TrySelect(node, target))
            {
                return;
            }
        }
    }

    private static bool TrySelect(NavNode node, NavNode target)
    {
        if (ReferenceEquals(node, target))
        {
            node.IsSelected = true;
            return true;
        }

        return node.Children.Any(child => TrySelect(child, target));
    }

    private LibraryNavViewModel? Vm => DataContext as LibraryNavViewModel;

    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Vm is not null && e.NewValue is NavNode node && Vm.SelectedNode != node)
        {
            Vm.SelectedNode = node;
        }
    }

    /// <summary>右键未选中节点时先选中（保证菜单命令作用于正确节点，§4）。</summary>
    private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        var item = FindAncestor<TreeViewItem>(source);
        if (item?.DataContext is NavNode node)
        {
            item.IsSelected = true;
            if (Vm is not null && Vm.SelectedNode != node)
            {
                Vm.SelectedNode = node;
            }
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
