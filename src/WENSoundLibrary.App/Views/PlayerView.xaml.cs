using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WENSoundLibrary.App.ViewModels;

namespace WENSoundLibrary.App.Views;

/// <summary>PlayerView 交互后端：Slider 拖动状态回传 VM；波形数据异步灌入控件。</summary>
public partial class PlayerView
{
    private PlayerViewModel? _vm;
    private double? _pendingSliderSeekSeconds;

    public PlayerView()
    {
        InitializeComponent();

        // Slider 的类处理器会先把 PreviewMouseLeftButtonDown 标记为已处理，
        // 普通 XAML 事件不会触发；用 handledEventsToo=true 才能可靠捕获轨道点击。
        PositionSlider.AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnPositionSliderMouseLeftButtonDown),
            handledEventsToo: true);
        PositionSlider.AddHandler(
            UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnPositionSliderMouseLeftButtonUp),
            handledEventsToo: true);

        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.WaveformChanged -= OnWaveformChanged;
            }

            _vm = DataContext as PlayerViewModel;
            if (_vm is not null)
            {
                _vm.WaveformChanged += OnWaveformChanged;
            }
        };

        Loaded += (_, _) =>
        {
            if (Waveform.ActualWidth > 0)
            {
                // 控件就绪后补一次波形
                _ = _vm;
            }
        };
    }

    private void OnWaveformChanged(object? sender, Core.Playback.WaveformData? data)
    {
        Waveform.SetWaveform(data);
    }

    private void OnDragStarted(object sender, DragStartedEventArgs e) => _vm?.BeginDrag();

    private void OnDragCompleted(object sender, DragCompletedEventArgs e) => _vm?.EndDrag();

    /// <summary>
    /// 进度条点击定位：如果按在 Thumb 上，交给拖动逻辑；按在轨道上则记录点击位置，
    /// 等鼠标抬起后提交一次定位。
    /// 不能只靠 Thumb.DragCompleted——点击轨道不会触发拖动，引擎位置永远不会更新。
    /// 也不能在抬起时读取 VM.Position：引擎 10Hz 位置事件可能在按下和抬起之间把它重置。
    /// </summary>
    private void OnPositionSliderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pendingSliderSeekSeconds = null;
        if (FindAncestor<Thumb>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (PositionSlider.ActualWidth <= 0 || PositionSlider.Maximum <= PositionSlider.Minimum)
        {
            return;
        }

        // 用 Slider 自身的坐标计算比例；Track 的坐标在自定义模板/方向设置下可能不可靠。
        var x = Math.Clamp(e.GetPosition(PositionSlider).X, 0d, PositionSlider.ActualWidth);
        var ratio = x / PositionSlider.ActualWidth;
        _pendingSliderSeekSeconds = PositionSlider.Minimum + ratio * (PositionSlider.Maximum - PositionSlider.Minimum);
    }

    private void OnPositionSliderMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var target = _pendingSliderSeekSeconds;
        _pendingSliderSeekSeconds = null;
        if (target is null)
        {
            return;
        }

        _vm?.SeekTo(target.Value, playIfPaused: true);
        e.Handled = true;
    }

    /// <summary>
    /// 波形单击：定位并从点击位置播放（点到哪就按到哪）。
    /// 双击：设入点；Shift+双击：设出点（§8 区间预听；Border 无双击事件，用 ClickCount 判定）。
    /// </summary>
    private void OnWaveformMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || _vm.Duration <= 0 || Waveform.ActualWidth <= 0)
        {
            return;
        }

        var pos = e.GetPosition(Waveform);
        var ratio = Math.Clamp(pos.X / Waveform.ActualWidth, 0d, 1d);
        var seconds = ratio * _vm.Duration;
        if (e.ClickCount == 2)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                _vm.SetOutAtSeconds(seconds);
            }
            else
            {
                _vm.SetInAtSeconds(seconds);
            }

            e.Handled = true;
            return;
        }

        _vm.SeekTo(seconds, playIfPaused: true);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    /// <summary>进度线更新（由 MainWindow 的 10Hz 分发触发）。</summary>
    public void RefreshProgress(double progress)
    {
        Waveform.Progress = progress;
    }
}
