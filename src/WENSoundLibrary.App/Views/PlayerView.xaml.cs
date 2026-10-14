using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WENSoundLibrary.App.ViewModels;

namespace WENSoundLibrary.App.Views;

/// <summary>PlayerView 交互后端：Slider 拖动状态回传 VM；波形数据异步灌入控件。</summary>
public partial class PlayerView
{
    private PlayerViewModel? _vm;

    public PlayerView()
    {
        InitializeComponent();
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

    /// <summary>进度线更新（由 MainWindow 的 10Hz 分发触发）。</summary>
    public void RefreshProgress(double progress)
    {
        Waveform.Progress = progress;
    }
}
