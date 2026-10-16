# WPF 渲染控制实验：最小深色窗口探针
# 目的：判定当前环境下 WPF 渲染管线是否整体失效（环境问题）还是仅本应用渲染失败。
# 方法：纯 PowerShell + XamlReader 创建 400x160 深色窗口（Bg #FF1E1E1E），
#       放置于桌面左下空闲区，屏幕捕获其像素。
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wpf-probe-20261016.txt"
$png = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wpf-probe-20261016.png"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start wpf-probe"

try {
    Add-Type -AssemblyName PresentationFramework -ErrorAction Stop
    Add-Type -AssemblyName PresentationCore -ErrorAction Stop
    Add-Type -AssemblyName WindowsBase -ErrorAction Stop
    Log "wpf_assemblies=True"
} catch {
    Log "wpf_assemblies=False err=$($_.Exception.Message)"
    exit 1
}

$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="WPF Probe" Width="500" Height="160" Background="#FF1E1E1E"
        WindowStartupLocation="Manual" Left="120" Top="860">
    <Grid>
        <TextBlock Text="PROBE DARK" Foreground="#FFF1F1F1" FontSize="28"
                   HorizontalAlignment="Center" VerticalAlignment="Center"/>
    </Grid>
</Window>
"@

try {
    $win = [System.Windows.Markup.XamlReader]::Parse($xaml)
    Log "xaml_parsed=True"
} catch {
    Log "xaml_parsed=False err=$($_.Exception.Message)"
    exit 1
}

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32Probe {
    [DllImport("user32.dll")]
    public static extern IntPtr GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public static System.Drawing.Bitmap ScreenCapture(IntPtr h) {
        RECT r;
        GetWindowRect(h, out r);
        int w = r.Right - r.Left;
        int hh = r.Bottom - r.Top;
        var bmp = new System.Drawing.Bitmap(w, hh);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
            g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(w, hh));
        }
        return bmp;
    }
    public static System.Drawing.Bitmap PrintCapture(IntPtr h, int w, int hh) {
        var bmp = new System.Drawing.Bitmap(w, hh);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
            IntPtr hdc = g.GetHdc();
            IntPtr memDC = CreateCompatibleDC(hdc);
            IntPtr hBitmap = CreateCompatibleBitmap(hdc, w, hh);
            IntPtr hOld = SelectObject(memDC, hBitmap);
            PrintWindow(h, memDC, 2);
            SelectObject(memDC, hOld);
            DeleteObject(hBitmap);
            DeleteDC(memDC);
            g.ReleaseHdc(hdc);
        }
        return bmp;
    }
}
'@

try {
    Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing.dll -ErrorAction Stop
    Log "pinvoke=True"
} catch {
    Log "pinvoke=False err=$($_.Exception.Message)"
    exit 1
}

$win.Show()
Start-Sleep -Seconds 8
$helper = New-Object System.Windows.Interop.WindowInteropHelper($win)
$hwnd = $helper.Handle
Log "hwnd=$hwnd"

$rect = New-Object W32Probe+RECT
$null = [W32Probe]::GetWindowRect($hwnd, [ref]$rect)
$w = $rect.Right - $rect.Left
$h = $rect.Bottom - $rect.Top
Log "rect=$($rect.Left),$($rect.Top) size=$w x $h"

# 1) 屏幕捕获（真实屏幕像素）
try {
    $bmp = [W32Probe]::ScreenCapture($hwnd)
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Log "screen_capture_saved=True size=$( (Get-Item $png).Length )"
} catch {
    Log "screen_capture_err=$($_.Exception.Message)"
}

# 2) 打印窗口捕获（离屏渲染测试）
$png2 = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wpf-probe-print-20261016.png"
try {
    $bmp2 = [W32Probe]::PrintCapture($hwnd, $w, $h)
    $bmp2.Save($png2, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp2.Dispose()
    Log "print_capture_saved=True size=$( (Get-Item $png2).Length )"
} catch {
    Log "print_capture_err=$($_.Exception.Message)"
}

# 3) 采样中心像素颜色（判定是否渲染出深色背景）
try {
    $bmp3 = [System.Drawing.Bitmap]::FromFile($png)
    $cx = [int]($bmp3.Width / 2)
    $cy = [int]($bmp3.Height / 2)
    $px = $bmp3.GetPixel($cx, $cy)
    Log "center_pixel=$($px.R),$($px.G),$($px.B)"
    $bmp3.Dispose()
} catch {
    Log "pixel_sample_err=$($_.Exception.Message)"
}

$win.Close()
Start-Sleep -Seconds 1
Log "script_end"
