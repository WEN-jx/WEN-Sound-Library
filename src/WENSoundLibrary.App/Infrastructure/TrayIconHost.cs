using System.Drawing;
using System.Windows.Forms;

namespace WENSoundLibrary.App.Infrastructure;

/// <summary>
/// 系统托盘图标（V8.1）：把窗口收进托盘后程序继续在后台运行。
/// 关闭/最小化到托盘是音效库这类常驻工具的标准行为（Soundly / SoundQ / SoundSeeker 同款），
/// 避免用户每次切走都得重新启动、重新加载几十万条索引。
/// 真正退出只经托盘菜单「退出」或主菜单「退出」。
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _icon;
    private bool _disposed;

    public TrayIconHost(string toolTip)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("设置…", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = toolTip.Length > 63 ? toolTip[..63] : toolTip, // NotifyIcon.Text 上限 63 字符
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>托盘双击 / 菜单「显示主窗口」。</summary>
    public event EventHandler? ShowRequested;

    /// <summary>托盘菜单「设置…」。</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>托盘菜单「退出」（唯一真正退出入口之一）。</summary>
    public event EventHandler? ExitRequested;

    /// <summary>首次收进托盘时提示一次，避免用户以为程序被关掉了。</summary>
    public void ShowBalloon(string title, string text)
    {
        try
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = text;
            _icon.ShowBalloonTip(4000);
        }
        catch (Exception)
        {
            // 气泡提示失败不影响运行（系统通知被禁用时常见）。
        }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            // 优先用 exe 内嵌图标（ApplicationIcon），与任务栏/开始菜单保持一致。
            var exe = Environment.ProcessPath;
            if (exe is not null && Icon.ExtractAssociatedIcon(exe) is { } icon)
            {
                return icon;
            }
        }
        catch (Exception)
        {
            // 落到系统默认图标。
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
