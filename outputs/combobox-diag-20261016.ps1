# ComboBox 自动化能力诊断：支持的模式、子元素、展开方式
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-diag-20261016.txt"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-diag-open-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start combobox-diag"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32Diag {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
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
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing.dll -ErrorAction Stop
Log "assemblies_ready"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
$appPid = $p.Id
Log "app_launched pid=$appPid"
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
$null = [W32Diag]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32Diag]::SWP_NOSIZE -bor [W32Diag]::SWP_NOZORDER -bor [W32Diag]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
Log "combobox_count=$($cbs.Count)"
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"

# 支持的模式
try {
    $pats = $cbElem.GetSupportedPatterns()
    $names = @()
    foreach ($pt in $pats) { $names += $pt.ProgrammaticName }
    Log "supported_patterns=$($names -join '|')"
} catch {
    Log "patterns_err=$($_.Exception.Message)"
}

# 子元素
try {
    $all = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsControlElementProperty, $true)
    $kids = $cbElem.FindAll([System.Windows.Automation.TreeScope]::Descendants, $all)
    Log "child_count=$($kids.Count)"
    foreach ($k in $kids) {
        Log "  child type=$($k.Current.ControlType.ProgrammaticName) name='$($k.Current.Name)' class=$($k.Current.ClassName) rect=$($k.Current.BoundingRectangle.Left),$($k.Current.BoundingRectangle.Top)"
    }
} catch {
    Log "kids_err=$($_.Exception.Message)"
}

# 尝试 ExpandCollapsePattern
try {
    $ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
    if ($cbElem.GetSupportedPatterns() -contains $ecp) {
        $pat = $cbElem.GetCurrentPattern($ecp)
        Log "expandcollapse_state_before=$($pat.Current.ExpandCollapseState)"
        $pat.Expand()
        Log "expand_called=True"
        Start-Sleep -Seconds 2
        Log "expandcollapse_state_after=$($pat.Current.ExpandCollapseState)"
    } else {
        Log "expandcollapse_not_supported"
    }
} catch {
    Log "expand_err=$($_.Exception.Message)"
}

# 捕获
$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b = [W32Diag]::RegionCapture($rx, $ry, $rw, $rh)
    $b.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    Log "capture_saved=True region=$rx,$ry $rw x $rh"
} catch {
    Log "capture_err=$($_.Exception.Message)"
}

# 收起 + 关闭
try { $pat.Collapse() } catch { }
try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"
