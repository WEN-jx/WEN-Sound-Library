# ComboBox 展开 v7：PostMessage 注入点击 + 全屏捕获
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-v7-20261016.txt"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-v7-open-20261016.png"
$pngFull = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-v7-full-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start combobox-v7"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32V7 {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public static IntPtr MakeLParam(int x, int y) {
        return (IntPtr)(((uint)y << 16) | ((uint)x & 0xFFFF));
    }
    public static System.Drawing.Bitmap RegionCapture(int x, int y, int w, int h) {
        var bmp = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
            g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
        }
        return bmp;
    }
    public static void Sample(String png, int ax, int ay, String tag) {
        try {
            var bmp = new System.Drawing.Bitmap(png);
            int w = bmp.Width; int h = bmp.Height;
            int x = ax < 0 ? w + ax : ax;
            int y = ay < 0 ? h + ay : ay;
            if (x < 0) x = 0; if (y < 0) y = 0;
            if (x >= w) x = w - 1; if (y >= h) y = h - 1;
            var px = bmp.GetPixel(x, y);
            Console.WriteLine("PIXEL " + tag + " abs=" + x + "," + y + " rgb=" + px.R + "," + px.G + "," + px.B);
            bmp.Dispose();
        } catch (Exception e) {
            Console.WriteLine("PIXEL " + tag + " err=" + e.Message);
        }
    }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing.dll -ErrorAction Stop
Log "assemblies_ready"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log "app_launched pid=$($p.Id)"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 40) {
    $p.Refresh()
    if ($p.HasExited) { break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { Log "FATAL no window"; exit 1 }
Start-Sleep -Seconds 10

$iconic = [W32V7]::IsIconic($hwnd)
if ($iconic) { $null = [W32V7]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32V7]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32V7]::SWP_NOSIZE -bor [W32V7]::SWP_NOZORDER -bor [W32V7]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"

# 窗口与客户区原点
$r0 = New-Object W32V7+RECT
$null = [W32V7]::GetWindowRect($hwnd, [ref]$r0)
Log "window_rect=$($r0.Left),$($r0.Top) $($r0.Right - $r0.Left)x$($r0.Bottom - $r0.Top)"

# 切换按钮的客户坐标（ComboBox 屏幕右缘内侧 8px，垂直中心）
$toggleScreenX = [int]($cbRect.Right - 8)
$toggleScreenY = [int]($cbRect.Top + $cbRect.Height / 2)
# 客户原点 ≈ 窗口原点 + (0, 标题栏高度)。WPF 标准窗口标题栏约 31px
$clientX = $toggleScreenX - $r0.Left
$clientY = $toggleScreenY - ($r0.Top + 31)
Log "toggle_screen=$toggleScreenX,$toggleScreenY client=$clientX,$clientY"

# PostMessage 注入点击
$ok1 = [W32V7]::PostMessage($hwnd, [W32V7]::WM_LBUTTONDOWN, (New-Object IntPtr(1)), [W32V7]::MakeLParam($clientX, $clientY))
Log "post_lbuttondown=$ok1"
Start-Sleep -Milliseconds 100
$ok2 = [W32V7]::PostMessage($hwnd, [W32V7]::WM_LBUTTONUP, [IntPtr]::Zero, [W32V7]::MakeLParam($clientX, $clientY))
Log "post_lbuttonup=$ok2"
Start-Sleep -Seconds 2

# 全屏捕获
try {
    $b = New-Object System.Drawing.Bitmap([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width, [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
    $b.Save($pngFull, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $b.Dispose()
    Log "full_capture_saved=True"
} catch {
    Log "full_capture_err=$($_.Exception.Message)"
}

$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b2 = [W32V7]::RegionCapture($rx, $ry, $rw, $rh)
    $b2.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b2.Dispose()
    Log "capture_saved=True region=$rx,$ry $rw x $rh"
    [W32V7]::Sample($pngOpen, 40, 14, "combobox-body")
    [W32V7]::Sample($pngOpen, 40, 40, "popup-item1")
    [W32V7]::Sample($pngOpen, 40, 64, "popup-item2")
    [W32V7]::Sample($pngOpen, 40, 88, "popup-item3")
    [W32V7]::Sample($pngOpen, 40, 112, "popup-item4")
} catch {
    Log "capture_err=$($_.Exception.Message)"
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
