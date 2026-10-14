using System.Windows;
using System.Windows.Controls;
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
}
