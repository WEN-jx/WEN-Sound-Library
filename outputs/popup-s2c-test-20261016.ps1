# ScreenToClient 精确换算 + PostMessage 点击切换按钮
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\popup-s2c-test-20261016.txt"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start popup-s2c-test"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32S2C {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }
    public static IntPtr MakeLParam(int x, int y) {
        return (IntPtr)(((uint)y << 16) | ((uint)x & 0xFFFF));
    }
}
'@
Add-Type -TypeDefinition $src -ErrorAction Stop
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
$iconic = [W32S2C]::IsIconic($hwnd)
if ($iconic) { $null = [W32S2C]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32S2C]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32S2C]::SWP_NOSIZE -bor [W32S2C]::SWP_NOZORDER -bor [W32S2C]::SWP_SHOWWINDOW))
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

# ScreenToClient 精确换算切换按钮屏幕坐标
$pt = New-Object W32S2C+POINT
$pt.X = [int]($cbRect.Right - 8)
$pt.Y = [int]($cbRect.Top + $cbRect.Height / 2)
$ok = [W32S2C]::ScreenToClient($hwnd, [ref]$pt)
Log "screen_to_client=$ok client=$($pt.X),$($pt.Y) (screen=$($cbRect.Right - 8),$($cbRect.Top + $cbRect.Height / 2))"

# 先 MOUSEMOVE 再点击（模拟真实输入序列）
$null = [W32S2C]::PostMessage($hwnd, [W32S2C]::WM_MOUSEMOVE, [IntPtr]::Zero, [W32S2C]::MakeLParam($pt.X, $pt.Y))
Start-Sleep -Milliseconds 100
$null = [W32S2C]::PostMessage($hwnd, [W32S2C]::WM_LBUTTONDOWN, (New-Object IntPtr(1)), [W32S2C]::MakeLParam($pt.X, $pt.Y))
Start-Sleep -Milliseconds 100
$null = [W32S2C]::PostMessage($hwnd, [W32S2C]::WM_LBUTTONUP, [IntPtr]::Zero, [W32S2C]::MakeLParam($pt.X, $pt.Y))
Start-Sleep -Seconds 2
Log "state_after_click=$($pat.Current.ExpandCollapseState)"

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
