using System.Windows;
using System.Windows.Controls;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Keyboard = System.Windows.Input.Keyboard;
using ModifierKeys = System.Windows.Input.ModifierKeys;
using WENSoundLibrary.App.ViewModels;

namespace WENSoundLibrary.App.Views;

/// <summary>
/// 主窗口交互后端：键盘快捷键（§8：Space 播放暂停 / Enter 试听 / ↑↓ 上下一首 /
/// Esc 停止 / Ctrl+F 或 / 聚焦搜索 / F 收藏 / Ctrl+A 全选 / Ctrl+E 批量编辑 /
/// Ctrl+R 重命名 / Ctrl+T 任务中心）、波形进度刷新、窗口退出钩子。
/// </summary>
public partial class MainWindow
{
    private readonly AppHost _host;
    private readonly MainViewModel _vm;
    private readonly System.Windows.Threading.DispatcherTimer _progressTimer;

    public MainWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();

        _vm = new MainViewModel(host);
        DataContext = _vm;

        FileList.SortRequested += (_, field) => _vm.Search.CycleColumnSort(field);

        _progressTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _progressTimer.Tick += (_, _) =>
        {
            if (_vm.Player.Duration > 0 && DataContext is MainViewModel vm)
            {
                PlayerProgress(FindPlayerView(), vm);
            }
        };
        _progressTimer.Start();

        PreviewKeyDown += OnPreviewKeyDownHandler;

        Loaded += async (_, _) => await _vm.InitializeAsync();
        Closing += (_, _) =>
        {
            _progressTimer.Stop();
            _vm.Player.Engine.Dispose();
        };
    }

    /// <summary>聚焦全局搜索框（Ctrl+F / “/”）。</summary>
    public void FocusGlobalSearch()
    {
        GlobalSearchBox.Focus();
        GlobalSearchBox.SelectAll();
    }

    private PlayerView? FindPlayerView()
    {
        return FindDescendant<PlayerView>(this);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            var found = FindDescendant<T>(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void PlayerProgress(PlayerView? view, MainViewModel vm)
    {
        view?.RefreshProgress(vm.Player.Position / vm.Player.Maximum);
    }

    private async void OnPreviewKeyDownHandler(object? sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox)
        {
            // 文本编辑中让位给输入框（除 Esc）
            if (e.Key != Key.Escape)
            {
                return;
            }

            System.Windows.Input.Keyboard.ClearFocus();
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                _vm.Player.PlayPauseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                if (_vm.List.SelectedItem is { } row)
                {
                    await _vm.Player.AuditionAsync(row.Path, row.DisplayName);
                }

                e.Handled = true;
                break;
            case Key.Up:
                // §8：↑ 上一条（切到上一首并试听）
                _vm.Player.PreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down:
                // §8：↓ 下一条
                _vm.Player.NextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                // §8：Esc 停止播放（当前无打开辅助面板时）
                _vm.Player.StopCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Oem2: // “/”
            case Key.Divide:
                FocusGlobalSearch();
                e.Handled = true;
                break;
            case Key.F:
                // Ctrl+F = 聚焦全局搜索；F = 收藏切换（§8/§3）
                if (Keyboard.Modifiers == ModifierKeys.Control)
                {
                    FocusGlobalSearch();
                    e.Handled = true;
                    break;
                }

                if (Keyboard.Modifiers == ModifierKeys.None && _vm.List.SelectedItem is { } favoriteRow)
                {
                    _vm.List.ToggleFavoriteCommand.Execute(favoriteRow);
                }

                e.Handled = true;
                break;
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                if (FileList.VisualChild<System.Windows.Controls.ListView>() is { } list)
                {
                    list.SelectAll();
                }

                e.Handled = true;
                break;
            case Key.E when Keyboard.Modifiers == ModifierKeys.Control:
                _vm.BatchEditCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.R when Keyboard.Modifiers == ModifierKeys.Control:
                _vm.RenameCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.T when Keyboard.Modifiers == ModifierKeys.Control:
                _vm.TaskCenterCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnMenuExit(object sender, RoutedEventArgs e) => Close();

    private void OnMenuAbout(object sender, RoutedEventArgs e)
    {
        // 版本号取程序集版本（由 build_msi.sh -p:Version 注入，D6 修复：此前硬编码 1.0.0，
        // 升级后 About 仍显示 1.0.0，用户会误判升级失败）。
        var asmVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        var versionText = asmVersion is null
            ? "未知版本"
            : $"{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build}";
        System.Windows.MessageBox.Show(
            this,
            $"WEN Sound Library {versionText}\n专业音效库桌面管理（扫描 / 试听 / 检索 / 标签 / 描述 / 整理）。\n" +
            $"数据库：{_host.DatabasePath}",
            "关于",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}

/// <summary>可视化树查找扩展。</summary>
public static class VisualTreeExtensions
{
    public static T? VisualChild<T>(this DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var found = child.VisualChild<T>();
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
