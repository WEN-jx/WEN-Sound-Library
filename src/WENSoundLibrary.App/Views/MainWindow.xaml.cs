using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Keyboard = System.Windows.Input.Keyboard;
using ModifierKeys = System.Windows.Input.ModifierKeys;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.App.ViewModels;

namespace WENSoundLibrary.App.Views;

/// <summary>
/// 主窗口交互后端：键盘快捷键（§8：Space 播放暂停 / Enter 试听 / ↑↓ 上下一首 /
/// Esc 停止 / Ctrl+F 或 / 聚焦搜索 / F 收藏 / Ctrl+A 全选 / Ctrl+E 批量编辑 /
/// Ctrl+R 重命名 / Ctrl+T 任务中心）、波形进度刷新、窗口退出钩子。
/// </summary>
public partial class MainWindow
{
    private readonly MainViewModel _vm;
    private readonly System.Windows.Threading.DispatcherTimer _progressTimer;
    private readonly TrayIconHost _tray;
    private bool _reallyExit;

    public MainWindow(AppHost host)
    {
        InitializeComponent();

        _vm = new MainViewModel(host);
        DataContext = _vm;

        FileList.SortRequested += (_, field) =>
        {
            _vm.Search.CycleColumnSort(field);
            SyncSortIndicator();
        };

        Loaded += (_, _) =>
        {
            SyncSortIndicator();
            ApplyCompactToolbar(ActualWidth);
            HideToolBarOverflowButton();
        };

        SizeChanged += (_, e) =>
        {
            _vm.ApplyResponsiveLayout(e.NewSize.Width);
            ApplyCompactToolbar(e.NewSize.Width);
        };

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

        Loaded += async (_, _) =>
        {
            RestoreWindowGeometry();
            await _vm.InitializeAsync();

            // 数据目录不可用（移动硬盘没插等）时退回默认目录，这里如实告知，不弹窗打断。
            if (!string.IsNullOrWhiteSpace(App.StartupNotice))
            {
                _vm.Status.Show(App.StartupNotice);
            }
        };

        // 托盘：关闭 / 最小化默认收进后台继续运行（音效库类工具的标准行为）。
        _tray = new TrayIconHost("WEN Sound Library");
        _tray.ShowRequested += (_, _) => RestoreFromTray();
        _tray.SettingsRequested += (_, _) =>
        {
            RestoreFromTray();
            _vm.SettingsCommand.Execute(null);
        };
        _tray.ExitRequested += (_, _) => ExitApplication();
        Closing += OnWindowClosing;
        StateChanged += OnWindowStateChanged;
    }

    /// <summary>恢复上次窗口位置与大小（越界或分辨率变化时回退到居中默认值）。</summary>
    private void RestoreWindowGeometry()
    {
        var raw = _vm.Ui.WindowGeometry;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var parts = raw.Split(',');
        if (parts.Length < 5 ||
            !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var left) ||
            !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var top) ||
            !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width) ||
            !double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var height))
        {
            return;
        }

        width = Math.Max(MinWidth, width);
        height = Math.Max(MinHeight, height);

        // 屏幕被拔掉/分辨率变小后，旧坐标可能落在可视区域外——此时不恢复位置，只保留尺寸。
        var maxRight = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        var maxBottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        var visible = left + 80 >= SystemParameters.VirtualScreenLeft && left + 80 <= maxRight &&
                      top + 40 >= SystemParameters.VirtualScreenTop && top + 40 <= maxBottom;
        if (visible)
        {
            Left = left;
            Top = top;
        }

        Width = Math.Min(width, SystemParameters.VirtualScreenWidth);
        Height = Math.Min(height, SystemParameters.VirtualScreenHeight);

        if (parts[4] == "1")
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>保存窗口位置与大小（最大化时取还原尺寸，避免下次以满屏尺寸居中）。</summary>
    private void SaveWindowGeometry()
    {
        try
        {
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;
            if (bounds.Width < 100 || bounds.Height < 100)
            {
                return;
            }

            var state = WindowState == WindowState.Maximized ? 1 : 0;
            _vm.Ui.WindowGeometry = string.Join(',',
                bounds.Left.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                bounds.Top.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                bounds.Width.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                bounds.Height.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
                state);
        }
        catch (Exception)
        {
            // 几何记忆失败不影响退出。
        }
    }

    /// <summary>点关闭按钮：默认隐藏到托盘继续运行；真正退出走托盘菜单或主菜单「退出」。</summary>
    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        SaveWindowGeometry();
        if (_reallyExit)
        {
            _progressTimer.Stop();
            _vm.Player.Engine.Dispose();
            _tray.Dispose();
            return;
        }

        if (!_vm.Ui.CloseToTray)
        {
            _progressTimer.Stop();
            _vm.Player.Engine.Dispose();
            _tray.Dispose();
            return;
        }

        e.Cancel = true;
        Hide();
        if (!_vm.Ui.TrayHintShown)
        {
            _vm.Ui.TrayHintShown = true;
            _tray.ShowBalloon("WEN Sound Library 仍在后台运行",
                "扫描和计算不受影响。双击托盘图标可恢复窗口；右键 →「退出」才会真正关闭。");
        }
    }

    /// <summary>最小化：按设置收进托盘（不占任务栏）。</summary>
    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _vm.Ui.MinimizeToTray)
        {
            Hide();
        }
    }

    /// <summary>从托盘恢复：显示窗口、还原状态、置前。</summary>
    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false; // 先置顶再取消，确保从其他程序前台抢回焦点
    }

    /// <summary>唯一真正的退出路径（托盘菜单「退出」/ 主菜单「退出」）。</summary>
    private void ExitApplication()
    {
        _reallyExit = true;
        System.Windows.Application.Current?.Shutdown();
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

    /// <summary>
    /// 隐藏 WPF ToolBar 自带的溢出按钮：本窗口最小宽度 900，紧凑模式下全部按钮都能放下，
    /// 但默认模板仍会画出一个 16px 宽的空按钮（右侧白色竖条），既占位又无功能。
    /// </summary>
    private void HideToolBarOverflowButton()
    {
        var overflow = FindDescendantByName<System.Windows.Controls.Primitives.ToggleButton>(this, "OverflowButton");
        if (overflow is not null)
        {
            overflow.Visibility = Visibility.Collapsed;
        }
    }

    private static T? FindDescendantByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            var found = FindDescendantByName<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// 窄窗口工具栏适配：低于 1024px 时隐藏产品名（保留图标与当前范围），
    /// 腾出的空间让「菜单」与「设置」始终可见，而不是被 ToolBar 裁到溢出区。
    /// </summary>
    private void ApplyCompactToolbar(double width)
    {
        var compact = width < 1024;
        var visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        AppMarkText.Visibility = visibility;
        AppMarkDot.Visibility = visibility;
        SearchHost.Width = compact ? 240 : 280;
    }

    /// <summary>
    /// 把当前排序字段与方向回填为列头箭头（▲ 升序 / ▼ 降序）。
    /// 排序字段不是"名称/时长/体积"时（例如按修改时间），传 null 只清除箭头。
    /// </summary>
    private void SyncSortIndicator()
    {
        var field = _vm.Search.CurrentSortField switch
        {
            WENSoundLibrary.Core.Models.AudioSortField.Name => "name",
            WENSoundLibrary.Core.Models.AudioSortField.DurationMs => "duration",
            WENSoundLibrary.Core.Models.AudioSortField.FileSize => "size",
            _ => null,
        };
        FileList.UpdateSortIndicator(field, _vm.Search.CurrentSortDescending);
    }

    /// <summary>
    /// 关闭"↑/↓ 自动试听"时，方向键只在列表中移动选择（不播放）。
    /// 列表可能因虚拟化尚未生成容器，故用 ScrollIntoView 兜底。
    /// </summary>
    private void MoveSelectionBy(int delta)
    {
        if (FileList.VisualChild<System.Windows.Controls.ListView>() is not { } list || list.Items.Count == 0)
        {
            return;
        }

        var index = list.SelectedIndex;
        if (index < 0)
        {
            index = delta > 0 ? -1 : list.Items.Count;
        }

        var next = Math.Clamp(index + delta, 0, list.Items.Count - 1);
        list.SelectedIndex = next;
        list.ScrollIntoView(list.Items[next]);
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
                // §8：↑ 上一条；设置中可关闭"自动试听"，此时只移动选择
                if (_vm.Ui.AuditionOnArrow)
                {
                    _vm.Player.PreviousCommand.Execute(null);
                }
                else
                {
                    MoveSelectionBy(-1);
                }

                e.Handled = true;
                break;
            case Key.Down:
                // §8：↓ 下一条
                if (_vm.Ui.AuditionOnArrow)
                {
                    _vm.Player.NextCommand.Execute(null);
                }
                else
                {
                    MoveSelectionBy(1);
                }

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
            case Key.R when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                _vm.OrganizeCommand.Execute(null);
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
            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                // 显示/隐藏详情面板（收起后仍可从右侧窄条展开）
                _vm.ToggleDetailCollapseCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void OnMenuExit(object sender, RoutedEventArgs e) => ExitApplication();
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
