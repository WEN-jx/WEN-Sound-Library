# 同run对照实验 v2：1.0.2 应用 vs 最小探针（MainWindowHandle 轮询机制）
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wsl-vs-probe2-20261016.txt"
$appPng = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wsl-vs-probe2-app-20261016.png"
$probePng = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wsl-vs-probe2-probe-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start wsl-vs-probe2"

try {
    Add-Type -AssemblyName PresentationFramework -ErrorAction Stop
    Add-Type -AssemblyName PresentationCore -ErrorAction Stop
    Add-Type -AssemblyName WindowsBase -ErrorAction Stop
    Log "wpf_assemblies=True"
} catch {
    Log "wpf_assemblies=False err=$($_.Exception.Message)"
    exit 1
}

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32Cmp2 {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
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
    public static void Sample(String png, double rx, double ry, String tag) {
        try {
            var bmp = new System.Drawing.Bitmap(png);
            int x = (int)(bmp.Width * rx);
            int y = (int)(bmp.Height * ry);
            var px = bmp.GetPixel(x, y);
            Console.WriteLine("PIXEL " + tag + " rel=" + rx + "," + ry + " abs=" + x + "," + y + " rgb=" + px.R + "," + px.G + "," + px.B);
            bmp.Dispose();
        } catch (Exception e) {
            Console.WriteLine("PIXEL " + tag + " err=" + e.Message);
        }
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

# ---- 第一段：1.0.2 应用（MainWindowHandle 轮询） ----
$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log "app_launched pid=$($p.Id)"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 40) {
    $p.Refresh()
    if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
Log "app_hwnd=$($hwnd.ToInt64()) title=$($p.MainWindowTitle)"
if ($hwnd -ne [IntPtr]::Zero) {
    Start-Sleep -Seconds 15
    $rect = New-Object W32Cmp2+RECT
    $null = [W32Cmp2]::GetWindowRect($hwnd, [ref]$rect)
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    Log "app_rect=$($rect.Left),$($rect.Top) size=$w x $h"
    try {
        $bmp = [W32Cmp2]::ScreenCapture($hwnd)
        $bmp.Save($appPng, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Log "app_capture_saved=True"
        [W32Cmp2]::Sample($appPng, 0.5, 0.5, "app-center")
        [W32Cmp2]::Sample($appPng, 0.09, 0.55, "app-nav")
        [W32Cmp2]::Sample($appPng, 0.5, 0.12, "app-topmenu")
    } catch {
        Log "app_capture_err=$($_.Exception.Message)"
    }
} else {
    Log "app_hwnd_not_found"
}
try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"

# ---- 第二段：最小探针（同run、紧接着） ----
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
    $win.Show()
    Start-Sleep -Seconds 6
    $helper = New-Object System.Windows.Interop.WindowInteropHelper($win)
    $phwnd = $helper.Handle
    Log "probe_hwnd=$($phwnd.ToInt64())"
    $prect = New-Object W32Cmp2+RECT
    $null = [W32Cmp2]::GetWindowRect($phwnd, [ref]$prect)
    Log "probe_rect=$($prect.Left),$($prect.Top)"
    $pbmp = [W32Cmp2]::ScreenCapture($phwnd)
    $pbmp.Save($probePng, [System.Drawing.Imaging.ImageFormat]::Png)
    $pbmp.Dispose()
    Log "probe_capture_saved=True"
    [W32Cmp2]::Sample($probePng, 0.5, 0.5, "probe-center")
    [W32Cmp2]::Sample($probePng, 0.2, 0.5, "probe-left")
    $win.Close()
} catch {
    Log "probe_err=$($_.Exception.Message)"
}
Log "script_end"
