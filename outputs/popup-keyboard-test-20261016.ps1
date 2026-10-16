# 最后尝试：UIA SetFocus + PostMessage Alt+Down 键盘展开
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\popup-keyboard-test-20261016.txt"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start popup-keyboard-test"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32PK {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_KEYUP = 0x0101;
    public const uint WM_SYSKEYDOWN = 0x0104;
    public const uint WM_SYSKEYUP = 0x0105;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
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
$iconic = [W32PK]::IsIconic($hwnd)
if ($iconic) { $null = [W32PK]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32PK]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32PK]::SWP_NOSIZE -bor [W32PK]::SWP_NOZORDER -bor [W32PK]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]

$ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
$pat = $cbElem.GetCurrentPattern($ecp)
Log "state_before=$($pat.Current.ExpandCollapseState)"

# UIA SetFocus
try {
    $cbElem.SetFocus()
    Log "setfocus=True"
} catch {
    Log "setfocus_err=$($_.Exception.Message)"
}
Start-Sleep -Milliseconds 500

# PostMessage Alt+Down（打开下拉）
$null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_SYSKEYDOWN, (New-Object IntPtr(0x12)), [IntPtr]::Zero)  # VK_MENU
Start-Sleep -Milliseconds 50
$null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_KEYDOWN, (New-Object IntPtr(0x28)), [IntPtr]::Zero)     # VK_DOWN
Start-Sleep -Milliseconds 50
$null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_KEYUP, (New-Object IntPtr(0x28)), [IntPtr]::Zero)
Start-Sleep -Milliseconds 50
$null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_SYSKEYUP, (New-Object IntPtr(0x12)), [IntPtr]::Zero)
Start-Sleep -Seconds 2
Log "state_after_altdown=$($pat.Current.ExpandCollapseState)"

# 若仍未开，试 Down 键单独（WPF 部分版本 Down 也开下拉）
if ($pat.Current.ExpandCollapseState -eq "Collapsed") {
    $null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_KEYDOWN, (New-Object IntPtr(0x28)), [IntPtr]::Zero)
    Start-Sleep -Milliseconds 50
    $null = [W32PK]::PostMessage($hwnd, [W32PK]::WM_KEYUP, (New-Object IntPtr(0x28)), [IntPtr]::Zero)
    Start-Sleep -Seconds 2
    Log "state_after_down=$($pat.Current.ExpandCollapseState)"
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
