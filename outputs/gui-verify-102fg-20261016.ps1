# GUI verify 1.0.2 fixed build (ASCII-only, incremental report)
# Evidence: launch from portable 1.0.2, control inventory, main window screenshot
$ErrorActionPreference = 'Continue'
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
$rep = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-verify-102-20261016.txt"
$pngMain = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-mainwindow-102fg-20261016.png"
$out = New-Object System.Collections.ArrayList
function Log($m) { $null = $out.Add($m); Set-Content -Path $rep -Value ($out -join "`n") -Encoding UTF8 }

Log "script_start 1.0.2 fixed build"
try {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    Add-Type -AssemblyName System.Drawing
    Log "assemblies_loaded"
} catch {
    Log ("assembly_err=" + $_)
}

$sig = @"
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out W32RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr ho);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
public struct W32RECT { public int Left; public int Top; public int Right; public int Bottom; }
"@
Add-Type -MemberDefinition $sig -Name W32V102 -Namespace WSL -PassThru | Out-Null
Log "pinvoke_loaded"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log ("launched pid=" + $p.Id)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 30) {
    $p.Refresh()
    if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
Log ("window_handle=" + $p.MainWindowHandle.ToInt64() + " title=" + $p.MainWindowTitle)
Log ("elapsed_ms=" + $sw.ElapsedMilliseconds)

$sigFg = @"
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
"@
Add-Type -MemberDefinition $sigFg -Name W32Fg -Namespace WSL -PassThru | Out-Null
$null = [WSL.W32Fg]::ShowWindow($p.MainWindowHandle, 9)
$null = [WSL.W32Fg]::SetForegroundWindow($p.MainWindowHandle)
Start-Sleep -Seconds 10
# main window screenshot
try {
    $rect = New-Object WSL.W32V102+W32RECT
    $null = [WSL.W32V102]::GetWindowRect($p.MainWindowHandle, [ref]$rect)
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    Log ("main_window_size=" + $w + "x" + $h)
    $hdcScreen = [WSL.W32V102]::GetWindowDC($p.MainWindowHandle)
    $hdcMem = [WSL.W32V102]::CreateCompatibleDC($hdcScreen)
    $hBmp = [WSL.W32V102]::CreateCompatibleBitmap($hdcScreen, $w, $h)
    $hbmpOld = [WSL.W32V102]::SelectObject($hdcMem, $hBmp)
    $ok = [WSL.W32V102]::PrintWindow($p.MainWindowHandle, $hdcMem, 2)
    Log ("printwindow_ok=" + $ok)
    if ($ok) {
        $bmp = [System.Drawing.Image]::FromHbitmap($hBmp)
        $bmp.Save($pngMain, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Log ("screenshot_saved=" + (Test-Path $pngMain))
    }
    $null = [WSL.W32V102]::SelectObject($hdcMem, $hbmpOld)
    $null = [WSL.W32V102]::DeleteObject($hBmp)
    $null = [WSL.W32V102]::DeleteDC($hdcMem)
    $null = [WSL.W32V102]::ReleaseDC($p.MainWindowHandle, $hdcScreen)
} catch {
    Log ("screenshot_err=" + $_)
}

# UIA control inventory
try {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    Log ("uia_root_name=" + $ae.Current.Name)
    $condB = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $btns = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condB)
    $en = 0; $dis = @()
    foreach ($b in $btns) {
        if ($b.Current.IsEnabled) { $en++ } else { $dis += $b.Current.Name }
    }
    Log ("buttons_total=" + $btns.Count + " enabled=" + $en + " disabled=" + $dis.Count)
    foreach ($d in $dis) { Log ("  DISABLED: " + $d) }
    $condCb = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
    $cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condCb)
    Log ("combobox_total=" + $cbs.Count)
    $condCk = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox)
    $cks = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condCk)
    Log ("checkbox_total=" + $cks.Count)
} catch {
    Log ("uia_err=" + $_.Exception.Message)
}

# close
try {
    $null = $p.CloseMainWindow()
    Start-Sleep -Seconds 2
    if (-not $p.HasExited) { $p.Kill() }
    Log ("app_closed=True exit=" + $p.ExitCode)
} catch {
    Log ("close_err=" + $_)
}
Log "script_end"
