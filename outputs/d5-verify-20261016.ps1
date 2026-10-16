# D5 修复验证：ComboBox 本体渲染 + 弹出功能保持
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d5-verify-20261016.txt"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d5-verify-combobox-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start d5-verify"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32D5V {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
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
            var px = bmp.GetPixel(ax, ay);
            Console.WriteLine("PIXEL " + tag + " abs=" + ax + "," + ay + " rgb=" + px.R + "," + px.G + "," + px.B);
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
$iconic = [W32D5V]::IsIconic($hwnd)
if ($iconic) { $null = [W32D5V]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32D5V]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32D5V]::SWP_NOSIZE -bor [W32D5V]::SWP_NOZORDER -bor [W32D5V]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height) enabled=$($cbElem.Current.IsEnabled)"

# 光标移开后捕获本体（非悬停态）
$null = [W32D5V]::SetCursorPos(2400, 200)
Start-Sleep -Milliseconds 500
$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b = [W32D5V]::RegionCapture($rx, $ry, $rw, $rh)
    $b.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    Log "capture_saved=True region=$rx,$ry $rw x $rh"
    # 本体中心与左部采样（预期 PanelAlt 45,45,48；对比修复前 236,236,236）
    [W32D5V]::Sample($pngOpen, 40, 14, "body-left")
    [W32D5V]::Sample($pngOpen, 100, 14, "body-center")
    [W32D5V]::Sample($pngOpen, 130, 14, "body-right-near-arrow")
} catch {
    Log "capture_err=$($_.Exception.Message)"
}

# 真实点击验证弹出功能保持
$ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
$pat = $cbElem.GetCurrentPattern($ecp)
Log "state_before=$($pat.Current.ExpandCollapseState)"
$screenX = [int]($cbRect.Right - 8)
$screenY = [int]($cbRect.Top + $cbRect.Height / 2)
$null = [W32D5V]::SetCursorPos($screenX, $screenY)
Start-Sleep -Milliseconds 300
[W32D5V]::mouse_event([W32D5V]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
Start-Sleep -Milliseconds 80
[W32D5V]::mouse_event([W32D5V]::MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
Start-Sleep -Seconds 2
Log "state_after_click=$($pat.Current.ExpandCollapseState)"

# 再捕获展开态（若弹出可渲染则能看见条目）
try {
    $b2 = [W32D5V]::RegionCapture($rx, $ry, $rw, $rh)
    $fn = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d5-verify-open-20261016.png"
    $b2.Save($fn, [System.Drawing.Imaging.ImageFormat]::Png)
    $b2.Dispose()
    Log "open_capture_saved=True"
    [W32D5V]::Sample($fn, 40, 40, "open-item1")
    [W32D5V]::Sample($fn, 40, 64, "open-item2")
} catch {
    Log "open_capture_err=$($_.Exception.Message)"
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
