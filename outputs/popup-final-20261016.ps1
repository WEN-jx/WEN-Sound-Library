# 弹出最终尝试：PostMessage → 失败则 SetForegroundWindow + 真实鼠标点击
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\popup-final-20261016.txt"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\popup-final-open-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start popup-final"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32PF {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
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
$iconic = [W32PF]::IsIconic($hwnd)
if ($iconic) { $null = [W32PF]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32PF]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32PF]::SWP_NOSIZE -bor [W32PF]::SWP_NOZORDER -bor [W32PF]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"

$ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
$pat = $cbElem.GetCurrentPattern($ecp)
Log "state_before=$($pat.Current.ExpandCollapseState)"

$pt = New-Object W32PF+POINT
$pt.X = [int]($cbRect.Right - 8)
$pt.Y = [int]($cbRect.Top + $cbRect.Height / 2)
$null = [W32PF]::ScreenToClient($hwnd, [ref]$pt)
$clickScreenX = $pt.X
$clickScreenY = $pt.Y
Log "click_client=$clickScreenX,$clickScreenY"

# 尝试1：PostMessage
$null = [W32PF]::PostMessage($hwnd, [W32PF]::WM_MOUSEMOVE, [IntPtr]::Zero, [W32PF]::MakeLParam($clickScreenX, $clickScreenY))
Start-Sleep -Milliseconds 100
$null = [W32PF]::PostMessage($hwnd, [W32PF]::WM_LBUTTONDOWN, (New-Object IntPtr(1)), [W32PF]::MakeLParam($clickScreenX, $clickScreenY))
Start-Sleep -Milliseconds 100
$null = [W32PF]::PostMessage($hwnd, [W32PF]::WM_LBUTTONUP, [IntPtr]::Zero, [W32PF]::MakeLParam($clickScreenX, $clickScreenY))
Start-Sleep -Seconds 2
$s1 = $pat.Current.ExpandCollapseState
Log "state_after_postmessage=$s1"

# 尝试2：前台激活 + 真实鼠标点击
if ($s1 -eq "Collapsed") {
    $fgOk = [W32PF]::SetForegroundWindow($hwnd)
    Log "setforeground=$fgOk"
    Start-Sleep -Seconds 1
    $screenX = [int]($cbRect.Right - 8)
    $screenY = [int]($cbRect.Top + $cbRect.Height / 2)
    Log "real_click_screen=$screenX,$screenY"
    $null = [W32PF]::SetCursorPos($screenX, $screenY)
    Start-Sleep -Milliseconds 300
    [W32PF]::mouse_event([W32PF]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
    Start-Sleep -Milliseconds 80
    [W32PF]::mouse_event([W32PF]::MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
    Start-Sleep -Seconds 2
    $s2 = $pat.Current.ExpandCollapseState
    Log "state_after_realclick=$s2"
}

$finalState = $pat.Current.ExpandCollapseState
Log "final_state=$finalState"

if ($finalState -eq "Expanded") {
    $rx = [int]$cbRect.Left - 4
    $ry = [int]$cbRect.Top - 6
    $rw = [int]$cbRect.Width + 8
    $rh = 320
    try {
        $b = [W32PF]::RegionCapture($rx, $ry, $rw, $rh)
        $b.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
        $b.Dispose()
        Log "capture_saved=True region=$rx,$ry $rw x $rh"
        [W32PF]::Sample($pngOpen, 40, 14, "combobox-body")
        [W32PF]::Sample($pngOpen, 40, 40, "popup-item1")
        [W32PF]::Sample($pngOpen, 40, 64, "popup-item2")
        [W32PF]::Sample($pngOpen, 40, 88, "popup-item3")
        [W32PF]::Sample($pngOpen, 40, 112, "popup-item4")
    } catch {
        Log "capture_err=$($_.Exception.Message)"
    }
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
